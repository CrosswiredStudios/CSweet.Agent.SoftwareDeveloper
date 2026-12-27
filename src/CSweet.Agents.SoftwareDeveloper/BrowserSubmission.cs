using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Run the submitted browser candidate's checks in dependency order before publication.</summary>
internal sealed class BrowserSubmission(string root, WorkspaceValidation validation, BoundedWorkspaceShell shell,
    BrowserSmokeCheck.Session smoke, BrowserScenarioCheck.Session scenarios, bool requireSmoke, bool requireScenarios,
    IReadOnlyList<string> requiredPackageChecks, WorkspaceTimeoutRepair? timeoutRepair = null, IntegrationRepair? integration = null)
{
    internal async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome candidate, CancellationToken token)
    {
        var submitted = candidate.Validations.Select(check => check.Command.Trim()).ToHashSet(StringComparer.Ordinal);
        candidate = candidate with { Validations = [.. candidate.Validations,
            .. requiredPackageChecks.Where(command => !submitted.Contains(command))
                .Select(command => new SoftwareDevelopmentValidation(command, false, -1))] };
        candidate = await PlannedVerification.IncludeLockedRestoreAsync(root, candidate, token);
        if (timeoutRepair is { } repair && candidate.Validations.Any(v => v.Command.Trim() == repair.Command) &&
            WorkspaceValidation.SourceFingerprint(root) == repair.Source &&
            !validation.Summary(root).Validations.Any(v => v.Command == repair.Command && v.Succeeded && v.ExitCode == 0))
            return candidate with { Validations = [new(repair.Command, false, -1, repair.Guidance)] };
        var recordRequested = candidate.BrowserObservationRecords is { Length: > 0 } ||
            candidate.Validations.Any(v => WorkItemVerifications.IsBrowserScenariosReceipt(v.Command.Trim(), true, 0));
        if (!requireSmoke && !requireScenarios && !recordRequested)
        {
            var checkedProject = await validation.VerifyAsync(candidate, shell, root, token);
            return scenarios.BindEvidence(smoke.BindEvidence(checkedProject, false), false);
        }
        var smokeTargets = new Dictionary<string, bool>(StringComparer.Ordinal);
        var interactions = new Dictionary<string, HashSet<string>>(BrowserRecordBindings.Paths);
        var projectChecks = new List<SoftwareDevelopmentValidation>();
        foreach (var check in candidate.Validations.DistinctBy(check => check.Command.Trim(), StringComparer.Ordinal))
        {
            var command = check.Command.Trim();
            var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (WorkspaceValidation.IsStandalone(command) && WorkItemVerifications.IsBrowserSmokeReceipt(command, true, 0, new("browser-smoke")))
                smokeTargets[args[2]] = smokeTargets.GetValueOrDefault(args[2]) || args.Contains("--canvas");
            else if (WorkspaceValidation.IsStandalone(command) && WorkItemVerifications.IsBrowserScenariosReceipt(command, true, 0))
                AddInteraction(args[2], WorkItemVerifications.ScenarioRecords(command));
            else if (command.Split([' ', '\t', '('], 2)[0] is not ("check_browser_build" or "run_browser_scenarios"))
                projectChecks.Add(check with { Command = command });
        }
        // A conventional build declared by the project still runs if the engineer lists only tests or the restore.
        if (!projectChecks.Any(check => IsBuild(check.Command)) && await PlannedVerification.ReadPackageAsync(root, token) is { } package)
        {
            using (package)
            {
                var manifest = package.RootElement;
                if (manifest.ValueKind == JsonValueKind.Object && manifest.TryGetProperty("scripts", out var scripts) &&
                    scripts.ValueKind == JsonValueKind.Object && scripts.TryGetProperty("build", out var build) &&
                    build.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(build.GetString()) &&
                    PlannedVerification.DeclaredManager(manifest, root) is { } manager && manager is ("npm" or "pnpm" or "yarn" or "bun"))
                    projectChecks.Add(new(manager + " run build", false, -1));
            }
        }
        // A successful dependency restore invalidates earlier build and browser evidence even
        // when the source bytes match. Execute each submitted command once per final candidate.
        var capture = requireScenarios || recordRequested;
        var preparation = projectChecks.Where(check => !capture || IsRestore(check.Command) || IsBuild(check.Command))
            .OrderBy(check => IsRestore(check.Command) ? 0 : IsBuild(check.Command) ? 1 : 2).ToArray();
        var assertions = projectChecks.Where(check => capture && !IsRestore(check.Command) && !IsBuild(check.Command)).ToArray();
        for (var pass = 0; ; pass++)
        {
            var source = capture ? WorkspaceValidation.SourceFingerprint(root) : null;
            var verified = await validation.VerifyAsync(candidate with { Validations = preparation }, shell, root, token, PrepareCommand);
            if (verified.Validations.Any(check => !check.Succeeded)) return verified;
            var evidence = verified.Validations.ToList();

            var directory = candidate.BrowserBuildDirectory ?? (capture ? scenarios.BuildDirectory : null) ?? smoke.BuildDirectory
                ?? interactions.Keys.FirstOrDefault() ?? smokeTargets.Keys.FirstOrDefault() ?? DiscoverOutput(root);
            if (directory is null) return Failure("browserBuildDirectory",
                "Identify the static output directory in browserBuildDirectory. A single dist, build or out containing index.html can be detected automatically.");

            try
            {
                // Validate the path even for scenario-only tickets.
                var output = new BrowserOutput(root);
                directory = output.Resolve(directory);
                BrowserSmokeCheck.Command(directory, false);
                var primary = requireScenarios || candidate.BrowserObservationRecords is { Length: > 0 } ? directory : null;
                if (requireSmoke) smokeTargets.TryAdd(directory, false);
                var features = capture ? BrowserFeatureIndex.Read(root, output) : new BrowserFeatureIndex();
                var requests = new Dictionary<string, HashSet<string>>(BrowserRecordBindings.Paths);
                void Request(string build, IEnumerable<string> paths)
                {
                    if (!requests.TryGetValue(build, out var records)) requests.Add(build, records = new(BrowserRecordBindings.Paths));
                    records.UnionWith(paths);
                }
                foreach (var (build, paths) in interactions) Request(output.Resolve(build), paths);
                features.Register(Request);
                if (integration != null && capture && pass == 0)
                    await scenarios.RefreshConflictsAsync(integration, token);
                var resolved = scenarios.Bindings.Resolve(requests, primary, candidate.BrowserObservationRecords ??
                    (directory == scenarios.BuildDirectory ? scenarios.ObservationRecords : null));
                foreach (var (target, records) in resolved)
                {
                    var scenario = await scenarios.VerifySubmissionAsync(target, records.Order(StringComparer.Ordinal).ToArray(), token);
                    if (scenario.Succeeded)
                    {
                        var verifiedFeatures = features.Verify(root, target, records);
                        if (verifiedFeatures.Count > 0)
                            scenario = scenario with { DiagnosticExcerpt = string.Join(", ", verifiedFeatures.Take(12)) + "\n" + scenario.DiagnosticExcerpt };
                    }
                    evidence.Add(scenario);
                    if (!scenario.Succeeded) return candidate with { Validations = evidence };
                }
                // A scenario may regenerate a committed observation record. Verify the resulting candidate once.
                if (resolved.Count > 0 && source != WorkspaceValidation.SourceFingerprint(root))
                {
                    if (pass == 0) continue;
                    return Failure("run_browser_scenarios", "The observation records changed again on the second verification of the candidate.");
                }
                // Project assertions consume the SDK's stable output. Never count the generation
                // command as a project test, silently discard it, or accept an earlier receipt.
                if (assertions.Length > 0)
                {
                    var checks = await validation.VerifyAsync(candidate with { Validations = assertions }, shell, root, token, PrepareCommand);
                    if (checks.Validations.Any(check => !check.Succeeded)) return checks;
                    // Preserve the published receipt order even though generation precedes assertions.
                    evidence.InsertRange(preparation.Length, checks.Validations);
                }
                foreach (var group in smokeTargets.GroupBy(pair => output.Resolve(pair.Key), BrowserRecordBindings.Paths))
                {
                    var result = await smoke.VerifySubmissionAsync(group.Key, group.Any(pair => pair.Value), token);
                    evidence.Add(result);
                    if (!result.Succeeded) break;
                }
                return candidate with { Validations = evidence };
            }
            catch (ArgumentException error)
            {
                return Failure("browser submission", error.Message);
            }
        }

        SoftwareDevelopmentOutcome Failure(string command, string detail) =>
            candidate with { Validations = [new(command, false, -1, detail)] };

        void AddInteraction(string directory, IEnumerable<string> records)
        {
            if (!interactions.TryGetValue(directory, out var paths)) interactions.Add(directory, paths = new(BrowserRecordBindings.Paths));
            paths.UnionWith(records.Select(path => path.Replace('\\', '/')));
        }
    }

    private static string? DiscoverOutput(string root)
    {
        var directories = new[] { "dist", "build", "out" }.Where(dir => File.Exists(Path.Combine(root, dir, "index.html"))).ToArray();
        return directories.Length == 1 ? directories[0] : null;
    }

    private static bool IsBuild(string command) => command.Trim() is "npm run build" or "pnpm run build" or "yarn build" or "yarn run build" or "bun run build";

    private static bool IsRestore(string command)
    {
        var words = command.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return words is ["npm" or "pnpm" or "yarn" or "bun", "install" or "ci", ..] or ["dotnet", "restore", ..];
    }

    private string? PrepareCommand(string command)
    {
        var words = command.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words is not ["pnpm" or "bun" or "yarn", "install", ..] ||
            !words.Any(flag => flag is "--frozen-lockfile" or "--immutable")) return null;
        // A command targeting another install directory needs its own clean-install semantics.
        if (words.Skip(2).Select(flag => flag.Split('=')[0]).Any(flag =>
            flag is "--dir" or "-C" or "--cwd" or "--modules-dir" or "--prefix" or "--global" or "-g"))
            return "This restore targets a different install location. Supply the project's clean-install script so verification clears the intended dependencies.";
        var modules = new DirectoryInfo(Path.Combine(root, "node_modules"));
        if (!modules.Exists) return null;
        if (modules.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "Clean restore requires a workspace-local node_modules directory.";
        try { modules.Delete(recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "Could not clear the assigned workspace's node_modules before the frozen restore: " + error.Message;
        }
        return null;
    }
}
