using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>
/// The shared browser scenario run (SDK 5.25.0) for tickets that declare browser interaction: the same runner the
/// technical reviewer requires and QA repeats. Super Awesome Games ticket 38 (2026-11-13): with only a smoke check, the
/// engineer could not observe behavior, so the page judged itself and the record transcribed intent.
/// </summary>
internal static class BrowserScenarioCheck
{
    internal const string RecordOwnership =
        "For browser scenarios, supply events and checks via window.csweetScenarios.run(). The SDK evaluates them. " +
        "Only run_browser_scenarios may write csweet:observed blocks. Pass each record with exactly one build target. " +
        "Never reproduce the runner, its renderer or its verdict in a project script. Keep site and fixture records separate. " +
        "For inherited competing writers, retain required project APIs and fixtures, retire duplicate capture code, and derive " +
        "any required extra view from the SDK capture. Verify agreement read-only, including a deliberately mismatched control. " +
        "Keep interpretation outside generated blocks without copying measurements.\n" + BrowserFeatureIndex.Guidance;

    internal static bool Required(WorkItem item) => WorkItemVerifications.BrowserInteraction(item.Planning) is not null;

    internal static string AssignmentNote(WorkItem item)
    {
        if (!Required(item)) return "";
        var criteria = string.Join(", ", WorkItemVerifications.InteractionCriteria(item.Planning));
        return $"Exercise acceptance criteria {criteria} (zero-based) through actual game input. On ?csweet-scenarios expose " +
            "window.csweetScenarios.run() returning {contract:1, scenarios:[{id,events,checks}]} within 10 seconds. " +
            "Events carry type, t and actual data. Each check names its criterion, expected and observed values, comparison " +
            "(equals, atMost, atLeast or includes), and evidence indexes into the emitted events. Use run_browser_scenarios for early diagnostics. " +
            "Plan the observation that would disprove each criterion. For transitions, capture immutable before, trigger and after snapshots with sequence numbers. " +
            "Capture the actual triggering values before reset or mutation. Wait for the specific event, assert no early or duplicate transition, and distinguish the restored state. " +
            "For visible changes independently measure the rendered output after drawing. Internal state alone cannot prove visibility. " +
            "Exercise a negative control for each failure mode. Name new Markdown records in browserObservationRecords. Submission discovers existing records, builds the candidate, runs the scenarios, " +
            "regenerates the measured sections, and runs any required smoke check. Keep interpretation outside the measured section. QA repeats the run.";
    }

    internal static async Task PrepareAsync(string root, CancellationToken token)
    {
        Directory.CreateDirectory(Path.Combine(root, ".csweet"));
        await File.WriteAllTextAsync(Path.Combine(root, BrowserScenarios.RunnerPath), BrowserScenarios.RunnerScript,
            new System.Text.UTF8Encoding(false), token);
    }

    internal sealed class Session(string root, WorkspaceProgress progress, BoundedWorkspaceShell shell,
        Func<CancellationToken, Task> checkpoint, BrowserSmokeCheck.Session? requiredSmoke = null, DevelopmentWorkflow? workflow = null)
    {
        private string? successfulSource;
        internal BrowserRecordBindings Bindings { get; } = new(root);
        private long successfulInputs;
        private string? successfulCommand;
        internal string? BuildDirectory { get; private set; }
        internal string[]? ObservationRecords { get; private set; }
        private SoftwareDevelopmentValidation? lastResult;

        /// <summary>The latest run passed and nothing changed since (its own record regeneration is part of the run).</summary>
        internal bool Passed => successfulSource is not null && successfulInputs == progress.Validations.InputRevision &&
            successfulSource == WorkspaceValidation.SourceFingerprint(root);

        private bool attempted;
        internal async Task<string?> TryFirstBuildAsync(string directory, CancellationToken token)
        {
            if (attempted || directory.Length > 0 && requiredSmoke is { Passed: false }) return null;
            if (directory.Length == 0)
            {
                var builds = new[] { "dist", "build", "out" }.Where(dir => File.Exists(Path.Combine(root, dir, "index.html"))).ToArray();
                if (builds.Length != 1) return null;
                directory = builds[0];
            }
            // A partial run gives the author early observations. Only an explicit final run binds the delivery receipt.
            return await RunAsync(directory, [], token, diagnosticOnly: true);
        }

        private async Task<string> RunAsync(string buildDirectory, string[]? observationRecords, CancellationToken token, bool diagnosticOnly, bool submission = false)
        {
            attempted = true;
            successfulSource = null;
            var command = BrowserScenarios.Command(buildDirectory, observationRecords);
            Bindings.CheckWrite(buildDirectory, observationRecords ?? []);
            if (!submission)
            {
                BuildDirectory = buildDirectory;
                ObservationRecords = diagnosticOnly ? null : observationRecords;
            }
            await PrepareAsync(root, token); // Restore the trusted runner if project content changed it.
            var result = await progress.RunShellCoreAsync(shell, command, token);
            var output = result.Output;
            string? observations = null;
            if (result.Output.Contains("\"capture\":\"test-results/browser-scenarios/capture.json\"", StringComparison.Ordinal))
            {
                observations = ReadObservations(root, result.Succeeded);
                // The capture carries individual assertions. Track the suite's executed command once.
                workflow?.ObserveCheck(command, result.Succeeded, result.Succeeded ? "" : observations.Trim());
                output += observations;
            }
            lastResult = new(command, result.Succeeded, result.ExitCode, result.Succeeded ? observations?.Trim() : output);
            if (result.Succeeded && !diagnosticOnly)
            {
                // The run regenerates the records' measured sections; that is its output, not a later edit. Bind its receipt
                // to the resulting source so publication does not see the regenerated records as a change after validation.
                successfulSource = WorkspaceValidation.SourceFingerprint(root);
                progress.Validations.Record(command, new ShellResult(result.Output, "", 0, TimeSpan.Zero, false), successfulSource);
                successfulInputs = progress.Validations.InputRevision;
                successfulCommand = command;
                if (requiredSmoke is not null && !submission)
                    output += "\nBrowser smoke on the final scenario output: " + await requiredSmoke.CheckScenarioOutputAsync(buildDirectory, token);
            }
            await WorkspaceCheckpoint.SaveAsync(checkpoint, token);
            return output;
        }

        internal async Task<SoftwareDevelopmentValidation> VerifySubmissionAsync(string directory, string[]? records, CancellationToken token)
        {
            await RunAsync(directory, records, token, diagnosticOnly: false, submission: true);
            return lastResult!;
        }

        internal async Task<string?> RefreshConflictsAsync(IntegrationRepair repair, CancellationToken token)
        {
            var results = new List<string>();
            try
            {
                foreach (var group in Bindings.GeneratedConflicts(repair))
                {
                    if (!File.Exists(Path.Combine(root, group.Key, "index.html"))) continue;
                    var run = await VerifySubmissionAsync(group.Key, group.Order(StringComparer.Ordinal).ToArray(), token);
                    results.Add($"{run.Command} exited {run.ExitCode}");
                }
            }
            catch (ArgumentException ex) { return "Confirm browser record ownership before proceeding. " + ex.Message; }
            return results.Count == 0 ? null : "SDK integration refresh. Verify the combined build before submission. " +
                string.Join("\n", results);
        }

        internal async Task<string> RecoverRecordsAsync(CancellationToken token)
        {
            // Repair the checkpoint before the first project assertion or model turn.
            // These runs never substitute for final verification of the submitted source.
            var targets = Bindings.RecoveryTargets().ToArray();
            if (targets.Length < 2)
                throw new OperationalDevelopmentException("The assigned base has no distinct published browser targets for these records. Reconcile their ownership before retrying.");
            var results = new List<string>();
            foreach (var group in targets)
            {
                var run = await VerifySubmissionAsync(group.Key, group.Order(StringComparer.Ordinal).ToArray(), token);
                results.Add($"{run.Command} exited {run.ExitCode}");
            }
            return "Browser records refreshed from the assigned base mapping. Preserve these separate targets and verify the current candidate. " +
                string.Join("\n", results);
        }

        internal AIFunction Tool() => AIFunctionFactory.Create(
            (string buildDirectory, string[]? observationRecords, CancellationToken token) => RunAsync(buildDirectory, observationRecords, token, false), "run_browser_scenarios",
            "Run the shared browser scenario runner on the built static output in real prepared Chromium: it opens the build with " +
            "?csweet-scenarios, calls window.csweetScenarios.run(), and judges every check from its expected and observed values " +
            "(a check whose observation cites no emitted event fails). Pass the observation records (workspace-relative .md) " +
            "for this build only in observationRecords. Use separate calls for different build directories. Returns the failed checks; fix the " +
            "game or a wrong expectation and run again after your last source edit. QA repeats the same run on the same build.");

        private static string ReadObservations(string root, bool succeeded)
        {
            var path = root;
            foreach (var component in new[] { "test-results", "browser-scenarios", "capture.json" })
            {
                path = Path.Combine(path, component);
                if (!Path.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return "";
            }
            if (new FileInfo(path).Length > 8_000_000) return "";
            using var capture = JsonDocument.Parse(File.ReadAllBytes(path));
            var evaluation = capture.RootElement.GetProperty("evaluation");
            var details = new List<string>();
            var count = 0;
            foreach (var scenario in evaluation.GetProperty("scenarios").EnumerateArray())
            {
                var events = scenario.GetProperty("events");
                foreach (var check in scenario.GetProperty("checks").EnumerateArray())
                {
                    var name = $"{scenario.GetProperty("id").GetString()}/{check.GetProperty("name").GetString()}";
                    var passed = check.GetProperty("passed").GetBoolean();
                    count++;
                    var difference = passed ? "" : $"expected {check.GetProperty("expected")}, observed {check.GetProperty("observed")}";
                    if (details.Count >= 4 || passed != succeeded) continue;
                    var cited = check.GetProperty("evidence").EnumerateArray().Select(index => index.GetInt32())
                        .Where(i => i >= 0 && i < events.GetArrayLength()).Take(3).Select(i => $"{i}={events[i]}");
                    var detail = passed
                        ? $"{name}: {check.GetProperty("comparison")} expected {check.GetProperty("expected")}, observed {check.GetProperty("observed")}. Cited emitted events: [{string.Join(", ", cited)}]"
                        : $"{name}: {difference}. Cited emitted events: [{string.Join(", ", cited)}]";
                    details.Add(detail[..Math.Min(700, detail.Length)]);
                }
            }
            var heading = succeeded ? $"\nChromium scenario run passed {count} checks. Showing {details.Count}." : "";
            return heading + (details.Count > 0 ? "\n" + string.Join("\n", details) : "");
        }

        /// <summary>
        /// Replaces tool-call notation with the trusted receipt when the run passed on current source. Only a required run
        /// adds the failing "missing receipt" entry.
        /// </summary>
        internal SoftwareDevelopmentOutcome BindEvidence(SoftwareDevelopmentOutcome outcome, bool required)
        {
            var validations = outcome.Validations.Where(x => !System.Text.RegularExpressions.Regex.IsMatch(
                x.Command.TrimStart(), @"^run_browser_scenarios(?:\s|\(|$)")).ToList();
            if (Passed && lastResult is not null && !validations.Any(x => x.Command == successfulCommand && !x.Succeeded))
            {
                validations.RemoveAll(x => x.Command == successfulCommand);
                validations.Add(lastResult);
            }
            if (required && !Passed) validations.Add(new("run_browser_scenarios", false, -1,
                "No passing current-source browser scenario run. This ticket declares browser interaction: implement the browser scenario " +
                "contract, build, call run_browser_scenarios with every observation record, and fix what it reports; a smoke check, unit " +
                "tests or reasoning from source do not replace observed behavior."));
            return outcome with { Validations = validations };
        }
    }
}
