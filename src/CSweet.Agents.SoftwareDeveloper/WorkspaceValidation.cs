using System.Security.Cryptography;
using System.Text;
using Microsoft.Agents.AI.Tools.Shell;
using CSweet.Agent.SDK;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Execution receipts, rather than model-written exit codes, gate publication.</summary>
internal sealed class WorkspaceValidation
{
    private readonly Dictionary<string, (string Source, SoftwareDevelopmentValidation Result)> _receipts = new(StringComparer.Ordinal);
    internal long InputRevision { get; private set; }
    private readonly Queue<(string Command, string Source, string Diagnostic)> _failures = new();
    private readonly Dictionary<string, string> _environments = new(StringComparer.Ordinal);
    private readonly HashSet<string> _restored = new(StringComparer.Ordinal);
    private WorkspaceValidationInputs? _inputs;

    // Only broker-returned checks for this exact assignment can cross callbacks.
    // Never import an outcome file, model claim, old summary without an environment,
    // or a substitute for a fresh browser measurement, dependency restore or review.
    internal void BindCheckpoint(GitWorkspaceResult workspace, long revision, string scope,
        AgentRuntimeContext context, bool allowReuse)
    {
        _inputs = WorkspaceValidationInputs.Bind(workspace, revision, scope, SoftwareDeveloperProfile.Version, context);
        if (!allowReuse || _inputs is null || workspace.ResumeSummary is not { } summary) return;
        var source = SourceFingerprint(workspace.Path);
        var environment = _inputs.Fingerprint();
        foreach (var check in summary.PassingChecks(source, environment))
        {
            if (!IsProjectCheck(check.Command)) continue;
            _receipts[check.Command] = (source, new(check.Command, true, 0));
            _restored.Add(check.Command);
            _environments[check.Command] = environment!;
        }
    }

    // Arbitrary commands can have side effects even when they returned zero.
    private static bool IsProjectCheck(string command) => IsStandalone(command) &&
        command != ActionVerification.Command &&
        System.Text.RegularExpressions.Regex.IsMatch(command,
            @"\A(?!.*(?:browser|smoke|playwright|scenario|capture))(?:(?:npm|pnpm|yarn|bun) (?:run )?(?:verify|test|check|lint|typecheck)(?::[\w-]+)*|python3? -m unittest|dotnet test|(?:node|python3?) (?:[\w-]+/)*(?:verify|test|check|lint)[\w.-]*\.(?:js|mjs|cjs|py)(?: --[\w-]+)*)\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal bool HasRestoredCheck(string command, string root) =>
        _restored.Contains(command) && _receipts[command].Source == SourceFingerprint(root) &&
        _environments[command] == _inputs?.Fingerprint();

    internal bool ObservedFailure(string command, string currentSource, string diagnostic) =>
        _failures.Any(f => f.Command == command && f.Source != currentSource &&
            f.Diagnostic.Contains(diagnostic, StringComparison.Ordinal));

    internal CSweet.Agent.SDK.WorkspaceResumeSummary Summary(string root)
    {
        var source = SourceFingerprint(root);
        var environment = _environments.Count > 0 ? _inputs?.Fingerprint() : null;
        var checks = _receipts.Where(x => x.Value.Source == source && x.Key.Length <= 512 &&
            (!_environments.TryGetValue(x.Key, out var observed) || observed == (environment ?? ""))).TakeLast(16)
            .Select(x => new WorkspaceValidationReceipt(x.Key, x.Value.Result.Succeeded, x.Value.Result.ExitCode)).ToArray();
        return new(source, checks) { EnvironmentFingerprint = environment };
    }

    internal const string Guidance = "Validation evidence must use a single supported executable command with its actual exit code. " +
        "Pipelines, chaining, redirection, command substitution and status masking are not accepted. " +
        "Use project test scripts (for example node scripts/verify-build.mjs or python3 tests/verify_assets.py) " +
        "that assert the required behavior and exit 0 only when it holds. A grep absence check normally exits 1 when no match exists; " +
        "express that expectation in an assertion script instead of reporting an intentional failure or masking it with || true. " +
        "Generate deliverable evidence before final verification. Declared checks must validate the retained output or write fresh captures to temporary storage. " +
        "A successful file listing alone does not assert that prohibited files are absent.";

    internal static bool IsStandalone(string command)
    {
        if (string.IsNullOrWhiteSpace(command) || command.Length > 2048) return false;
        var arguments = new List<string>();
        var word = new StringBuilder();
        var quote = '\0';
        var started = false;
        for (var index = 0; index < command.Length; index++)
        {
            var c = command[index];
            if (c is '\r' or '\n' or '\0') return false;
            if (quote == '\'')
            {
                if (c == '\'') quote = '\0'; else word.Append(c);
                continue;
            }
            if (c == '\\')
            {
                if (++index == command.Length || command[index] is '\r' or '\n' or '\0') return false;
                // Double quotes only escape these characters in the supported shell syntax.
                if (quote == '"' && command[index] is not ('"' or '\\' or '$' or '`')) word.Append('\\');
                word.Append(command[index]); started = true; continue;
            }
            if (c is '$' or '`') return false;
            if (quote == '"')
            {
                if (c == '"') quote = '\0'; else word.Append(c);
                continue;
            }
            if (c is '\'' or '"') { quote = c; started = true; continue; }
            if (c is '|' or ';' or '&' or '>' or '<' or '(' or ')' or '#') return false;
            if (char.IsWhiteSpace(c))
            {
                if (started) { arguments.Add(word.ToString()); word.Clear(); started = false; }
            }
            else { word.Append(c); started = true; }
        }
        if (quote != '\0') return false;
        if (started) arguments.Add(word.ToString());
        if (arguments.Count == 0 || !new[] { "npm", "npx", "node", "dotnet", "python", "python3", "pytest", "cargo", "go", "tsc", "vitest", "pnpm", "yarn", "bun", "deno", "make", "cmake", "gradle", "mvn", "grep", "find", "rg" }
            .Contains(arguments[0], StringComparer.Ordinal)) return false;
        // These search options execute other commands or mutate the tree, rather than validate it.
        return arguments[0] switch
        {
            "find" => !arguments.Skip(1).Any(x => x is "-exec" or "-execdir" or "-ok" or "-okdir" or "-delete" or "-fprint" or "-fprint0" or "-fprintf" or "-fls"),
            "rg" => !arguments.Skip(1).Any(x => x == "--pre" || x.StartsWith("--pre=", StringComparison.Ordinal)),
            _ => true
        };
    }

    internal async Task<SoftwareDevelopmentOutcome> VerifyWithRepairAsync(SoftwareDevelopmentOutcome outcome,
        BoundedWorkspaceShell shell, string root,
        Func<SoftwareDevelopmentOutcome, CancellationToken, Task<SoftwareDevelopmentOutcome>> repair, CancellationToken token,
        Func<SoftwareDevelopmentOutcome, CancellationToken, Task<SoftwareDevelopmentOutcome>>? verifyCandidate = null)
    {
        var controlCorrectionOffered = false;
        IReadOnlyList<ReviewCommandPair> lastRejected = [];
        for (var pass = 0; ; pass++)
        {
            token.ThrowIfCancellationRequested();
            outcome = verifyCandidate is null ? await VerifyAsync(outcome, shell, root, token) : await verifyCandidate(outcome, token);
            if (outcome.Validations.Count > 0 && outcome.Validations.All(x => x.Succeeded && x.ExitCode == 0) ||
                pass == 2 || controlCorrectionOffered ||
                DevelopmentDiagnostics.MissingToolDecision(outcome, "current ticket") is not null)
                return outcome;
            // A repeated incompatible pairing needs a different test design. A third
            // pass over the same plan cannot change that relationship.
            if (outcome.InvalidReviewPairs.Count > 0 && outcome.InvalidReviewPairs.SequenceEqual(lastRejected))
                return outcome;
            lastRejected = outcome.InvalidReviewPairs;
            var verified = outcome;
            controlCorrectionOffered = verified.UnprovenFixes.Count > 0;
            outcome = await repair(verified, token);
            foreach (var finding in verified.UnprovenFixes.Concat(lastRejected.Select(p => p.FindingId)))
            {
                if (outcome.FindingResolutions?.Any(r => r.FindingId == finding &&
                    r.Resolution is FindingResolutionKinds.Fixed or FindingResolutionKinds.NeedsDecision) == true) continue;
                return verified with { Validations = [.. verified.Validations, new("regression " + finding, false, -1,
                    "The correction removed or relabeled a fix whose behavioral proof failed. Independent evidence is still required.")] };
            }
        }
    }

    internal void Record(string command, ShellResult result, string source)
    {
        // Dependency directories are deliberately excluded from source snapshots/fingerprints.
        // A successful restore changes runtime inputs even when lock/source bytes are identical.
        // Keep audit history, but require fresh validation after those inputs change.
        var words = command.Split([' ', '\t', '\r', '\n'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (!result.TimedOut && result.ExitCode == 0 && words.Length >= 2 &&
            (words[0] is "npm" or "pnpm" or "yarn" or "bun" && words[1] is "ci" or "install" or "add" or "update" or "remove" ||
             words[0] == "dotnet" && words[1] == "restore"))
        {
            _receipts.Clear();
            _restored.Clear();
            _environments.Clear();
            InputRevision++;
        }
        if (IsStandalone(command))
        {
            _restored.Remove(command);
            _environments.Remove(command);
            if (_inputs is not null && IsProjectCheck(command) && result.ExitCode == 0 && !result.TimedOut)
            {
                if (_inputs.Fingerprint() is { } environment) _environments[command] = environment;
                else _environments[command] = ""; // cannot be exported as a reusable pass
            }
            var diagnostic = result.ExitCode == 0 ? (command == ActionVerification.Command ?
                result.Stdout.Split('\n').LastOrDefault(line => line.StartsWith("ACTION_CHECKS_PASSED ", StringComparison.Ordinal) && line.Length <= 6000)?.TrimEnd('\r') : null) : new string((result.Stderr + "\n" + result.Stdout)
                .Where(x => !char.IsControl(x) || x is '\n' or '\r' or '\t').TakeLast(6000).ToArray());
            _receipts[command] = (source, new(command, !result.TimedOut && result.ExitCode == 0, result.ExitCode, diagnostic));
            if (!result.TimedOut && result.ExitCode is > 0 and < 126 && diagnostic is not null)
            {
                if (_failures.Count == 64) _failures.Dequeue();
                _failures.Enqueue((command, source, diagnostic));
            }
        }
    }

    internal async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome outcome, BoundedWorkspaceShell shell,
        string root, CancellationToken token, Func<string, string?>? prepareFreshCommand = null)
    {
        var source = SourceFingerprint(root);
        var verified = new List<SoftwareDevelopmentValidation>();
        foreach (var declared in outcome.Validations)
        {
            if (!IsStandalone(declared.Command))
            {
                verified.Add(new(declared.Command, false, -1, "Validation must be a standalone executable command. Shell pipelines, chaining and status masking are not evidence."));
                if (prepareFreshCommand is not null) break;
                continue;
            }
            if (prepareFreshCommand?.Invoke(declared.Command) is { } preparationError)
            {
                verified.Add(new(declared.Command, false, -1, preparationError));
                break;
            }
            var reused = HasRestoredCheck(declared.Command, root);
            if (!_receipts.TryGetValue(declared.Command, out var receipt) || receipt.Source != source ||
                !reused && (prepareFreshCommand is not null || _restored.Contains(declared.Command)))
            {
                var result = await shell.RunAsync(declared.Command, token);
                if (SourceFingerprint(root) != source)
                {
                    // The command's exit code describes a different tree. A bounded repair can
                    // validate the real output without regenerating the files it is publishing.
                    return outcome with { MutatingCheck = declared.Command,
                        Validations = [new(declared.Command, false, -1, EvidenceMutationException.Guidance)] };
                }
                Record(declared.Command, result, source);
                receipt = _receipts[declared.Command];
            }
            verified.Add(receipt.Result);
            if (prepareFreshCommand is not null && !receipt.Result.Succeeded) break;
        }
        if (source != SourceFingerprint(root))
            throw new OperationalDevelopmentException("Validation changed source files; validate the resulting source before publication.");
        return outcome with { Validations = verified };
    }

    internal static string SourceFingerprint(string root)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var pending = new Stack<string>(); pending.Push(root); var count = 0; long bytes = 0;
        while (pending.TryPop(out var directory))
        foreach (var path in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
        {
            if (directory == Path.Combine(root, ".csweet") && Path.GetFileName(path) != "pipeline.json") continue;
            if (++count > 20000) throw new OperationalDevelopmentException("Validation source inventory exceeds its bound.");
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (directory == root && Path.GetFileName(path) == ".csweet") pending.Push(path);
                else if (Path.GetFileName(path) is not (".git" or ".csweet" or "node_modules" or "bin" or "obj" or "dist" or "build" or "coverage" or "test-results" or ".venv" or "target" or "__pycache__")) pending.Push(path);
                continue;
            }
            bytes += new FileInfo(path).Length;
            if (bytes > 64L * 1024 * 1024) throw new OperationalDevelopmentException("Validation source exceeds its hashing bound.");
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, path).Replace('\\', '/')));
            hash.AppendData([0]); using var input = File.OpenRead(path);
            var buffer = new byte[64 * 1024]; int read;
            while ((read = input.Read(buffer)) > 0) hash.AppendData(buffer.AsSpan(0, read));
            hash.AppendData([0]);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
