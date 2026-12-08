using CSweet.WorkManagement.Contracts;
using CSweet.Agent.SDK;
using System.Security.Cryptography;

namespace CSweet.Agents.SoftwareDeveloper;

internal static class ScenarioVerifierPreReview
{
    internal const string Command = "node .csweet/pre-review-scenario.mjs";

    internal static string[] NamedScenarios(WorkItem item)
    {
        // Only execute literal names in affirmative verification instructions. Never pass plan prose to the shell.
        var instructions = new[] { item.Description }.Concat(item.Planning?.Requirements ?? item.Delivery?.Requirements ?? item.Development?.Requirements ?? [])
            .Concat(item.Planning?.AcceptanceCriteria ?? []);
        var pattern = @"(?:^|[.\n]\s*)Verification:\s*(?:Run\s+)?`?npm run scenario -- (?<name>[a-zA-Z0-9][a-zA-Z0-9_-]{0,79})`?(?=$|[.;]|\s+(?:through|with|must|exits?|before|using|to)\b)";
        return instructions.Where(text => !string.IsNullOrWhiteSpace(text))
            .SelectMany(text => System.Text.RegularExpressions.Regex.Matches(text!, pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            .Select(match => match.Groups["name"].Value).Distinct(StringComparer.Ordinal).ToArray();
    }

    // This probe challenges one public verifier contract. Unrelated browser work publishes its own measured checks.
    internal static async Task<bool> AppliesAsync(WorkItem item, string root, CancellationToken token)
    {
        var plan = string.Join("\n", (item.Planning?.Requirements ?? []).Concat(item.Planning?.AcceptanceCriteria ?? [])
            .Concat(item.Planning?.Constraints ?? []));
        if (!plan.Contains("scripts/verify-scenario-harness.mjs", StringComparison.Ordinal) ||
            !plan.Contains("seed", StringComparison.OrdinalIgnoreCase) || !plan.Contains("reset", StringComparison.OrdinalIgnoreCase) ||
            !System.Text.RegularExpressions.Regex.IsMatch(plan, @"\b(?:without|no|prohibited|rejects?|fails?|exit 1)\b[^.\n]{0,220}\b(?:external assets|media requests?)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return false;
        using var manifest = await PlannedVerification.ReadPackageAsync(root, token);
        return manifest?.RootElement is { ValueKind: System.Text.Json.JsonValueKind.Object } package &&
            package.TryGetProperty("name", out var name) && name.ValueKind == System.Text.Json.JsonValueKind.String && name.GetString() == "prism-break";
    }

    internal static async Task<SoftwareDevelopmentOutcome> RunAsync(SoftwareDevelopmentOutcome outcome, string root,
        BoundedWorkspaceShell shell, string checkpoint, CancellationToken token, string[]? namedScenarios = null, bool checkVerifier = true)
    {
        if (checkpoint.Length is not (40 or 64) || !checkpoint.All(char.IsAsciiHexDigit))
            throw new InvalidOperationException("Pre-review requires an acknowledged source checkpoint.");
        var helpers = Path.Combine(root, ".csweet");
        if (File.GetAttributes(helpers).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("The pre-review runner directory must be inside the workspace.");
        foreach (var name in new[] { "browser-record.mjs", "pre-review-scenario.mjs" })
        {
            using var resource = typeof(ScenarioVerifierPreReview).Assembly.GetManifestResourceStream(name)!;
            var path = Path.Combine(helpers, name);
            if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("The pre-review helper must be a regular workspace file.");
            await using var file = File.Create(path);
            await resource.CopyToAsync(file, token);
        }
        // Git workspaces clone the acknowledged object. Snapshot workspaces use the SDK's publishable archive.
        var snapshot = "pre-review-" + Guid.NewGuid().ToString("N");
        var sourcePath = Path.Combine(root, ".csweet", snapshot);
        Microsoft.Agents.AI.Tools.Shell.ShellResult run;
        try
        {
            var argument = checkpoint;
            if (!Directory.Exists(Path.Combine(root, ".git")))
            {
                var archive = await PlatformGitWorkspaceClient.CaptureSourceAsync(root, token);
                if (Convert.ToHexStringLower(SHA256.HashData(archive)) != checkpoint)
                    throw new InvalidOperationException("The submission changed after its pre-review checkpoint.");
                await PlatformGitWorkspaceClient.RestoreSourceAsync(archive, sourcePath, token);
                argument += " " + snapshot;
            }
            foreach (var scenario in namedScenarios ?? []) argument += " --scenario " + scenario;
            if (checkVerifier) argument += " --verifier";
            run = await shell.RunAsync(Command + " " + argument, token);
        }
        finally { if (Directory.Exists(sourcePath)) Directory.Delete(sourcePath, true); }
        var rows = run.Stdout.Split('\n', StringSplitOptions.TrimEntries)
            .Where(line => line.Contains(" | observed hits=", StringComparison.Ordinal)).ToList();
        var expected = (checkVerifier ? 6 : 0) + (namedScenarios?.Length ?? 0);
        var passed = !run.TimedOut && run.ExitCode == 0 && rows.Count == expected;
        var detail = $"Runtime verifier challenge on checkpoint {checkpoint}.\n" + string.Join("\n", rows);
        if (!passed) detail += "\n" + DevelopmentDiagnostics.SanitizeBlocker(run.Stderr);
        return outcome with { Validations = [.. outcome.Validations, new(Command, passed, !passed && run.ExitCode == 0 ? -1 : run.ExitCode, detail)] };
    }
}
