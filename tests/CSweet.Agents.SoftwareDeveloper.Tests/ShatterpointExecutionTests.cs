using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSweet.Agent.SDK;
using CSweet.Memory;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;
using Microsoft.Extensions.AI;
using Xunit.Abstractions;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

[CollectionDefinition("Assigned browser environment", DisableParallelization = true)]
public sealed class AssignedBrowserEnvironmentCollection;

[Collection("Assigned browser environment")]
public sealed class ShatterpointExecutionTests(ITestOutputHelper output)
{
    public static async Task<(WorkExecutionOutcomeV1 Outcome, byte[] Archive)> PublishRetainedFixtureAsync(ITestOutputHelper log)
    {
        AgentWorkResult? result = null;
        byte[]? snapshot = null;
        await new ShatterpointExecutionTests(log).RunAssignedAsync(true, "review-retained-fixture",
            report: reply => result = reply, save: bytes => snapshot = bytes);
        Assert.NotNull(snapshot);
        return (result!.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(JsonSerializerOptions.Web)!, snapshot);
    }
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static T Empty<T>() => JsonSerializer.Deserialize<T>("{}", Web)!;

    [Fact]
    public void Repository_setup_checks_the_site_and_only_fingerprints_the_declaration_in_runtime_state()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var setup = new RepositoryPipeline(".csweet/pipeline.json", "public");
            Assert.NotNull(setup.Gap(root.FullName));
            var system = root.CreateSubdirectory(".csweet");
            var path = Path.Combine(system.FullName, "pipeline.json");
            const string plan = """{"version":1,"steps":[],"outputs":[{"id":"web","kind":"static-site","path":"public"}]}""";
            File.WriteAllText(path, plan);
            Assert.Contains("index.html", setup.Gap(root.FullName));
            File.WriteAllText(Path.Combine(root.CreateSubdirectory("public").FullName, "index.html"), "<title>Demo</title>");
            Assert.Null(setup.Gap(root.FullName));
            Assert.NotNull((setup with { WebRoot = "other" }).Gap(root.FullName));
            var original = WorkspaceValidation.SourceFingerprint(root.FullName);
            File.WriteAllText(Path.Combine(system.FullName, "outcome.json"), "private");
            Assert.Equal(original, WorkspaceValidation.SourceFingerprint(root.FullName));
            File.WriteAllText(path, plan.Replace("public", "../external"));
            Assert.NotEqual(original, WorkspaceValidation.SourceFingerprint(root.FullName));
            Assert.NotNull(setup.Gap(root.FullName));
            File.WriteAllText(path, """{"version":1,"steps":[{"id":"build","argv":["node","build.mjs"]}],"outputs":[{"id":"web","kind":"static-site","path":"public"}]}""");
            Assert.Contains("Declare node", setup.Gap(root.FullName));
            File.WriteAllText(path, """{"version":1,"steps":[{"kind":"declare-software"}],"outputs":[]}""");
            Assert.Contains("$.steps[0].kind", setup.Gap(root.FullName));
            File.WriteAllText(path, """{"version":1,"steps":[],"outputs":[]}""");
            Assert.NotNull(setup.Gap(root.FullName));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact, Trait("Category", "AgentHarness")]
    public async Task Runnable_assignment_delivers_pipeline_in_the_verified_checkpoint()
    {
        byte[]? last = null;
        await RunAssignedAsync(true, "pipeline", save: bytes => last = bytes);
        using var archive = new ZipArchive(new MemoryStream(last!));
        Assert.NotNull(archive.GetEntry(".csweet/pipeline.json"));
        Assert.Null(archive.GetEntry(".csweet/outcome.json"));
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("incomplete-recover")]
    [InlineData("incomplete-repeat")]
    [InlineData("incomplete-loop")]
    [InlineData("incomplete-broker")]
    public Task Incomplete_generation_resumes_once_from_saved_edits_or_blocks_with_evidence(string mode) =>
        RunAssignedAsync(true, mode);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Completed_exchange_retains_source_and_decision_in_the_next_model_request() =>
        RunAssignedAsync(true, "compact-history");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Workspace_search_shows_locations_once_then_publishes_a_verified_edit() =>
        RunAssignedAsync(true, "search-history");

    private sealed class LiveRecoveryFactAttribute : FactAttribute
    {
        public LiveRecoveryFactAttribute()
        {
            if (TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY") is null)
                Skip = "Set CSWEET_RECOVERY_URL and CSWEET_RECOVERY_MODEL to exercise the recovery prompt.";
        }
    }

    [LiveRecoveryFact, Trait("Category", "AgentHarness")]
    public Task Live_developer_inspects_retained_source_after_incomplete_generation() =>
        RunAssignedAsync(true, "incomplete-live");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("timeout-repaired")]
    [InlineData("timeout-still-broken")]
    public Task Retried_verifier_requires_diagnosis_and_real_verification(string mode) => RunAssignedAsync(false, mode);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Assigned_developer_diagnoses_repairs_and_publishes_current_source(bool python) => RunAssignedAsync(python);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("progress")]
    [InlineData("repeats")]
    [InlineData("extended-limit")]
    [InlineData("no-plan")]
    public Task Assigned_developer_continues_only_on_verified_progress(string mode) => RunAssignedAsync(true, mode);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Work_input_question_pauses_before_publication() => RunAssignedAsync(true, "work-input");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Assigned_developer_resumes_after_the_inner_tool_iteration_limit() => RunAssignedAsync(true, "tool-limit");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Prism_Breaker_large_read_reaches_targeted_lines_and_verified_publication() =>
        RunAssignedAsync(true, "large-read");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Prism_Breaker_line_zero_returns_to_the_model_for_a_verified_edit() =>
        RunAssignedAsync(true, "line-zero");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Stale_guarded_edit_returns_current_lines_and_publishes_after_verified_repair() =>
        RunAssignedAsync(true, "stale-line");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Repeated_stale_guarded_edits_block_without_publication() =>
        RunAssignedAsync(true, "stale-line-repeated");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("review-red-green")]
    [InlineData("review-fixture")]
    [InlineData("review-retained-fixture")]
    [InlineData("review-preflight")]
    [InlineData("review-control")]
    [InlineData("review-wrong-control")]
    [InlineData("review-volatile-diagnostic")]
    [InlineData("review-volatile-uncorrected")]
    [InlineData("review-volatile-relabeled")]
    [InlineData("review-replaced-argument")]
    public Task Prism_Breaker_resubmission_requires_the_reported_failure(string mode) => RunAssignedAsync(true, mode);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("review-current-only")]
    [InlineData("review-current-omitted")]
    [InlineData("review-current-first-omitted")]
    public Task Three_review_rounds_publish_only_after_every_open_finding_is_proven(string mode) => RunAssignedAsync(true, mode);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("queue-cleared")]
    [InlineData("queue-still-busy")]
    public Task Prism_Breaker_queue_contention_resumes_or_returns_retryable_work(string mode) =>
        RunAssignedAsync(true, mode);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Long_publication_evidence_reaches_review_with_a_bounded_ticket_comment() =>
        RunAssignedAsync(true, "long-evidence");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Failed_clean_build_in_the_planned_pre_review_withholds_publication() =>
        RunAssignedAsync(true, "pre-review-required");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("scenario-skipped")]
    [InlineData("scenario-swallowed")]
    [InlineData("scenario-dispatched")]
    public Task Named_scenario_must_execute_and_propagate_runner_failure(string mode) => RunAssignedAsync(true, mode);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("orphan-publication")]
    [InlineData("correct-finding-report")]
    [InlineData("new-assignment-branch")]
    [InlineData("integrated-rework")]
    [InlineData("integrated-repeat")]
    [InlineData("different-publication")]
    public Task Unchanged_ticket_recovers_only_its_exact_published_commit(string mode) => RunAssignedAsync(true, mode);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Assigned_developer_checkpoints_and_continues_when_tool_limit_would_return_empty_stop() =>
        RunAssignedAsync(true, "empty-stop");

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Neon_Cascade_six_string_report_is_corrected_in_the_repair_session() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "report-corrected");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Neon_Cascade_six_string_report_rejected_twice_withholds_publication() =>
        RunAssignedAsync(true, "report-rejected");

    private static readonly JsonElement SubmittedProof = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-breakout-review-proof.json")));
    private static string ProofCommand => SubmittedProof.GetProperty("regressionCommand").GetString()!;
    private static readonly JsonElement ShellProof = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-break-shell-proof.json")));
    private const string StableAssertion = "observed canvasFound=false, canvasIsHtmlCanvas=false";
    private static bool VolatileProof(string? mode) => mode?.StartsWith("review-volatile-", StringComparison.Ordinal) == true;
    private const string FixtureArgument = "--negative-control negative-control-exit-codes-collapse-not-live-to-tripped";
    private static string ReplacedControl => SubmittedProof.GetProperty("negativeControlCommand").GetString()!;
    private static string IncidentReport => File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "neon-cascade-six-string-outcome.json"));

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public async Task First_build_returns_real_input_events_before_further_edits()
    {
        await RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "browser");
    }

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Assigned_developer_publishes_after_exporting_a_live_browser_record() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "record-export");

    [Fact, Trait("Category", "AgentHarness")]
    public async Task Unlaunchable_assigned_browser_reports_infrastructure_before_inference()
    {
        var node = OperatingSystem.IsWindows() ? "node.exe" : "node";
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => Path.Combine(dir.Trim('"'), node)).First(File.Exists);
        await RunWithBrowserAsync(path, "missing-browser");
    }

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Submission_rechecks_real_Chromium_after_frozen_restore_without_model_repair() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "submit-restored");

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Submission_returns_the_final_page_exception_and_withholds_publication() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "submit-broken");

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Prism_Breaker_submission_cannot_omit_the_failing_ticket_command() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "submit-omitted");

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Static_submission_recovers_from_blank_page_dump_and_checks_the_actual_build() =>
        RunWithBrowserAsync(BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable!, "submit-static");

    private async Task RunWithBrowserAsync(string executable, string mode)
    {
        var previous = Environment.GetEnvironmentVariable("CHROMIUM_PATH");
        try
        {
            Environment.SetEnvironmentVariable("CHROMIUM_PATH", executable);
            Assert.Contains(executable, PreparedBrowserRuntime.Guidance);
            await RunAssignedAsync(false, mode);
        }
        finally { Environment.SetEnvironmentVariable("CHROMIUM_PATH", previous); }
    }

    [Fact, Trait("Category", "AgentHarness")]
    public Task Ticket19_replays_eight_passing_checks_before_sizing_and_publishes_once() =>
        RunAssignedAsync(false, "ticket19");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Ticket24_repairs_early_exit_and_publishes_only_the_clean_rerun() =>
        RunAssignedAsync(false, "cleanup");

    private sealed class LiveCleanupAttribute : FactAttribute
    {
        public LiveCleanupAttribute()
        {
            if (TestModelEndpoint.FromEnvironment("CSWEET_PROOF") is null) Skip = "Configure a local model to judge the repair.";
        }
    }

    [LiveCleanup, Trait("Category", "AgentHarness"), Trait("Category", "LocalInference")]
    public Task Ticket24_local_model_selects_cleanup_before_publication() => RunAssignedAsync(false, "cleanup-live");

    private const string BrokenCheck = """
        import {spawn} from 'node:child_process';
        import {once} from 'node:events';
        const browser = process.platform === 'linux' ?
          spawn(process.execPath, ['-e', 'setTimeout(()=>{},30000)'], {detached:true,stdio:'ignore'}) : null;
        try {
          console.error('assertion failed before browser cleanup');
          process.exit(1);
        } finally {
          if (browser) { const closed = once(browser, 'close'); browser.kill(); await closed; }
        }
        """;

    private const string FixedCheck = """
        import {spawn} from 'node:child_process';
        import {once} from 'node:events';
        async function verify(fail) {
          const browser = spawn(process.execPath, ['-e', 'setTimeout(()=>{},30000)'], {stdio:'ignore'});
          const closed = once(browser, 'close');
          try { if (fail) throw Error('expected assertion'); }
          finally { browser.kill(); await closed; }
          return true;
        }
        import assert from 'node:assert/strict';
        await assert.rejects(verify(true), /expected assertion/);
        assert.equal(await verify(false), true);
        """;

    private static readonly string[] Ticket19Checks = Enumerable.Range(1, 8)
        .Select(n => $"node verify.mjs --case-{n}").ToArray();

    public async Task<AgentWorkResult> RunTimeoutRepairAsync(WorkExecutionAssignment delivery)
    {
        AgentWorkResult? observed = null;
        await RunAssignedAsync(false, "timeout-repaired", delivery, result => observed = result);
        return Assert.IsType<AgentWorkResult>(observed);
    }

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("mutation-blocked")]
    [InlineData("mutation-corrected")]
    public Task Evidence_writer_requires_a_read_only_check_before_publication(string mode) => RunAssignedAsync(true, mode);

    [LiveRecoveryFact, Trait("Category", "AgentHarness"), Trait("Category", "LiveModel")]
    public Task Live_repair_chooses_a_read_only_check_and_publishes() => RunAssignedAsync(true, "mutation-live");

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Overwritten_record_is_restored_before_work_and_published_with_its_own_target() =>
        BrowserTargetIncident.ExecuteAsync(null, output);

    [LiveRecoveryFact, Trait("Category", "AgentHarness"), Trait("Category", "LiveModel")]
    public Task Live_author_verifies_separate_browser_records_after_recovery() =>
        BrowserTargetIncident.ExecuteAsync(null, output, live: true);

    [Fact]
    public void Validation_repair_refuses_a_missing_changed_or_unrelated_checkpoint()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "module.py");
            File.WriteAllText(file, "original");
            var source = WorkspaceValidation.SourceFingerprint(root.FullName);
            var saved = new WorkspaceResumeSummary(source, []);
            var stage = Guid.NewGuid();
            var blocked = new WorkExecutionOutcomeV1(stage, Guid.NewGuid(), "Blocked", "blocked", "Failed check",
                JsonSerializer.SerializeToElement(new { }), [], []);
            var legacy = ValidationFailureException.Direction + "retained by this assignment";
            var current = ValidationFailureException.Direction + new string('b', 64) + " source " + source;
            Assert.Throws<OperationalDevelopmentException>(() =>
                ValidationFailureException.Resume(legacy, stage, [blocked], root.FullName, null, false));
            Assert.Throws<OperationalDevelopmentException>(() =>
                ValidationFailureException.Resume(current, Guid.NewGuid(), [blocked], root.FullName, saved, false));
            File.WriteAllText(file, "changed");
            foreach (var direction in new[] { legacy, current })
                Assert.Throws<OperationalDevelopmentException>(() =>
                    ValidationFailureException.Resume(direction, stage, [blocked], root.FullName, saved, false));
        }
        finally { root.Delete(recursive: true); }
    }

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Directed_validation_repair_rechecks_retained_outputs() => ValidationRepairIncident.RunAsync(output);

    [BrowserDeliveryRecipeTests.ChromiumFact, Trait("Category", "AgentHarness")]
    public Task Pipeline_output_and_folder_share_one_feature_capture() =>
        new ValidationRepairIncident(alias: true, initialSubmission: true).ExecuteAsync(null, output);

    [LiveRecoveryFact, Trait("Category", "AgentHarness"), Trait("Category", "LiveModel")]
    public Task Live_review_chooses_broken_fixture_and_proves_the_fix() => RunAssignedAsync(true, "review-live-fixture");

    [LiveRecoveryFact, Trait("Category", "AgentHarness"), Trait("Category", "LiveModel")]
    public Task Live_validation_repair_preserves_record_ownership() => ValidationRepairIncident.RunAsync(output, live: true);

    internal async Task RunAssignedAsync(bool python, string? mode = null, WorkExecutionAssignment? delivery = null,
        Action<AgentWorkResult>? report = null, byte[]? restore = null, Action<byte[]>? save = null,
        VerificationTrial? trial = null, InvoiceFixture? invoice = null, ValidationRepairIncident? incident = null)
    {
        var command = python ? "python -m unittest" : "pnpm run typecheck";
        var integrated = mode is "integrated-rework" or "integrated-repeat";
        var unchanged = integrated || mode is "orphan-publication" or "different-publication" or "correct-finding-report" or "new-assignment-branch";
        var module = python ? "player.py" : "player.mjs";
        var check = python ? "test_scene.py" : "scene.mjs";
        var fixture = new Dictionary<string, string>
        {
            [check] = python ? "import unittest\nfrom player import create_player\nclass Scene(unittest.TestCase):\n def test_player(self): self.assertEqual(create_player(), 1)\n"
                : "import { create_player } from './player.mjs';\nif (create_player() !== 1) throw Error('invalid player');\n",
            [module] = python ? "# initial module" : "// initial module"
        };
        if (unchanged) fixture[module] = "def create_player(): return 1\n";
        var targetRecovery = incident is { Browser: true } || mode is "target-recovery" or "target-live" or "target-conflict" or "target-conflict-live";
        if (targetRecovery)
        {
            command = "node verify-outputs.cjs";
            fixture["sample/index.html"] = TestPage("r").Replace("id:'retry'", "id:'sample-key'");
            fixture["web/index.html"] = TestPage("r").Replace("id:'retry'", "id:'site-key'");
            // Both records in the retained archive already contain the same successful site receipt.
            fixture["alpha.md"] = fixture["beta.md"] = """
                # Retain this interpretation
                <!-- csweet:observed:begin -->
                _Generated by the C-Sweet scenario runner. rerun `node .csweet/browser-scenarios.cjs web --record alpha.md --record beta.md` to regenerate it._
                ```json
                {"contract":1,"valid":true,"passed":true,"build":"old","problems":[],"scenarios":[{"id":"site-key","events":[],"checks":[]}]}
                ```
                <!-- csweet:observed:end -->
                """;
            if (incident != null)
                fixture["alpha.md"] = fixture["alpha.md"].Replace("web --record alpha.md --record beta.md", "sample --record alpha.md");
            if (incident is { Alias: true })
            {
                fixture[".csweet/pipeline.json"] = """
                    {"version":1,"steps":[],"software":[],"outputs":[{"id":"preview","kind":"static-site","path":"web"}]}
                    """;
                fixture["tests/browser-scenarios/site.json"] = """
                    {"build":"preview","record":"beta.md","id":"site-key","checks":["key"],"events":["retry-key"]}
                    """;
            }
            if (mode is "target-conflict" or "target-conflict-live")
            {
                foreach (var (path, directory) in new[] { ("alpha.md", "sample"), ("beta.md", "web") })
                {
                    var original = fixture[path].Replace("web --record alpha.md --record beta.md", directory + " --record " + path);
                    var json = original.Split('\n').Single(l => l.StartsWith("{"));
                    fixture[path] = original.Replace(json, "<<<<<<< upstream\n" + json + "\n=======\n" +
                        json.Replace("site-key", "other-key") + "\n>>>>>>> candidate");
                }
                fixture["tests/browser-scenarios/sample.json"] = """
                    {"build":"sample","record":"alpha.md","id":"sample-key","checks":["key"],"events":["retry-key"]}
                    """;
            }
            fixture["verify-outputs.cjs"] = """
                const fs = require('node:fs');
                for (const [file, name, target] of [['alpha.md','sample-key','sample'],['beta.md','site-key','web']]) {
                  const text = fs.readFileSync(file, 'utf8');
                  if (!text.includes('# Retain this interpretation') || !text.includes('#### '+name+': PASS') ||
                      !text.includes('browser-scenarios.cjs '+target+' --record '+file+'`') ||
                      text.split('<!-- csweet:observed:begin -->').length !== 2) throw Error('Wrong target: '+file);
                }
                console.log('Distinct outputs verified');
                """;
        }
        if (mode?.StartsWith("mutation-", StringComparison.Ordinal) == true)
        {
            fixture["record.md"] = "measured=1084\n";
            fixture["regenerate.mjs"] = "import {appendFileSync} from 'node:fs';appendFileSync('record.md','\\n');";
            fixture["verify.mjs"] = "import {readFileSync} from 'node:fs';if (readFileSync('record.md','utf8').trim() !== 'measured=1084') process.exit(1);";
        }
        if (mode == "pipeline") fixture["public/index.html"] = "Hello";
        if (mode?.StartsWith("review-", StringComparison.Ordinal) == true)
        {
            command = "python probe.py";
            fixture[module] = "def launches(target): return True\n";
            fixture["probe.py"] = "import sys\nfrom player import launches\n" +
                "observed = True if '--global-listener' in sys.argv else launches('body')\n" +
                "if observed: raise SystemExit('body Enter emitted ball-launched')\n";
        }
        if (mode == "review-retained-fixture")
        {
            command = "node scripts/verify-docblock-accuracy.mjs";
            fixture["restart.txt"] = "Four registration and dispatch sites.\n";
            fixture["scripts/verify-docblock-accuracy.mjs"] = """
                import { readFileSync } from 'node:fs';
                const doc = process.argv.includes('--stale-restart-docstring')
                    ? 'Three registration and dispatch sites.\n' : readFileSync('restart.txt', 'utf8');
                if (doc !== 'Four registration and dispatch sites.\n') {
                    console.error('restart test docstring misrepresents harness wiring');
                    process.exit(1);
                }
                """;
        }
        if (mode == "review-preflight")
        {
            command = "npm test";
            var executable = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(directory => Path.Combine(directory.Trim('"'), OperatingSystem.IsWindows() ? "node.exe" : "node")).First(File.Exists);
            var probe = (OperatingSystem.IsWindows() ? "call " : "") + $"\"{executable}\" probe.cjs";
            fixture["package.json"] = JsonSerializer.Serialize(new { name = "proof", version = "1.0.0",
                scripts = new Dictionary<string, string> { ["test"] = probe, ["test:broken-tooling"] = "node unrelated.cjs" } });
            fixture["package-lock.json"] = """{"name":"proof","version":"1.0.0","lockfileVersion":3,"packages":{"":{"name":"proof","version":"1.0.0"}}}""";
            fixture["probe.cjs"] = """
                const fs = require('node:fs');
                const broken = process.argv.includes('--global-listener');
                // Each command may run once. A rejected report must cost zero executions.
                fs.writeFileSync('.csweet/observed-' + broken, 'once', {flag:'wx'});
                if (broken) { console.error('body Enter emitted ball-launched'); process.exit(1); }
                """;
        }
        if (mode is "review-replaced-argument" or "review-repaired-pair")
        {
            command = ProofCommand;
            fixture["scripts/verify-entry-loop.mjs"] = """
                const broken = process.argv.includes('negative-control-exit-codes-collapse-not-live-to-tripped');
                if (broken) { console.error('ASSERTION_NOT_LIVE must be 3, found 1'); process.exit(1); }
                if (!process.argv.includes('--negative-control-exit-code-self-test')) process.exit(2);
                """;
        }
        if (VolatileProof(mode))
        {
            command = ShellProof.GetProperty("regressionCommand").GetString()!;
            fixture["scripts/verify-shell-page.mjs"] = """
                if (process.argv.includes('--broken-fixture')) {
                    console.error('CONTROL_REJECTED live page DOM must contain an executable <canvas id="shell"> element (observed canvasFound=false, canvasIsHtmlCanvas=false) at http://127.0.0.1:42017/');
                    process.exit(1);
                }
                """;
        }
        if (mode == "search-history")
        {
            var record = "UNRELATED_PAYLOAD" + new string('x', 224_099) + " lookupKey";
            for (var index = 0; index < 13; index++)
                fixture[$"evidence/report-{index}.md"] = $"Report {index}\n{record}\n";
            fixture["evidence/lookup.ts"] = string.Concat(Enumerable.Repeat("// source\n", 18000)) +
                "const lookupKey = 'TARGET_VALUE';\n// lookupKey\n// gap\nuse(lookupKey);";
        }
        if (mode == "large-read") fixture["scenario-loader.ts"] = string.Concat(Enumerable.Repeat("// scene\n", 18000)) + "const launchGate = false;";
        if (mode == "line-zero") fixture[module] += string.Concat(Enumerable.Repeat("\n# retained source", 3955));
        var submission = mode is "submit-restored" or "submit-broken" or "submit-omitted";
        var browserTest = submission || mode is "browser" or "missing-browser" or "submit-static";
        if (!python)
        {
            // pnpm on Windows may run via its standalone executable. Resolve the fixture's Node
            // interpreter explicitly so its implementation is the same on developer hosts and CI.
            var node = OperatingSystem.IsWindows() ? "node.exe" : "node";
            var executable = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(directory => Path.Combine(directory.Trim('"'), node)).First(File.Exists);
            fixture["package.json"] = JsonSerializer.Serialize(new { name = "shatterpoint-fixture",
                scripts = new { typecheck = OperatingSystem.IsWindows() ? $"call \"{executable}\" scene.mjs" : $"\"{executable}\" scene.mjs",
                    build = OperatingSystem.IsWindows() ? $"call \"{executable}\" build.cjs" : $"\"{executable}\" build.cjs" } });
            fixture["pnpm-lock.yaml"] = "lockfileVersion: '9.0'\nsettings:\n  autoInstallPeers: true\n  excludeLinksFromLockfile: false\nimporters:\n  .: {}\n";
            if (mode == "submit-omitted")
            {
                var manifest = System.Text.Json.Nodes.JsonNode.Parse(fixture["package.json"])!;
                manifest["scripts"]!["test:ball-launch"] = OperatingSystem.IsWindows()
                    ? $"call \"{executable}\" launch-check.cjs" : $"\"{executable}\" launch-check.cjs";
                fixture["package.json"] = manifest.ToJsonString();
                fixture["launch-check.cjs"] = "console.error('armed Enter did not launch'); process.exit(1);";
            }
        }
        if (browserTest)
        {
            // The first build deliberately expects the wrong key. The real browser reports the emitted key.
            fixture["build.cjs"] = """
                const fs = require('node:fs');
                fs.mkdirSync('dist', {recursive:true});
                fs.copyFileSync('index.html', 'dist/index.html');
                if (process.platform === 'linux') {
                    fs.mkdirSync('test-results', {recursive:true});
                    fs.writeFileSync('test-results/assigned-home.txt', require('node:os').homedir());
                }
                """;
            fixture["index.html"] = TestPage("Enter");
            if (mode == "browser")
            {
                const string old = """
                    <!-- csweet:observed:begin -->
                    ```json
                    {"contract":1,"valid":true,"passed":true,"build":"old","problems":[],"scenarios":[]}
                    ```
                    <!-- csweet:observed:end -->
                    """;
                fixture["observations/earlier.md"] = old;
                fixture["observations/archive.md"] = "<!-- csweet:observed:historical -->\n" + old;
                // This fails on the inherited record. Submission must generate the authoritative
                // block before the project assertion, then leave the block alone.
                fixture["read-record.cjs"] = """
                    const record = require('node:fs').readFileSync('observations/earlier.md', 'utf8');
                    if (record.includes('"build":"old"') || !record.includes('retry-key') ||
                        record.split('<!-- csweet:observed:begin -->').length !== 2) process.exit(1);
                    """;
            }
            command = "pnpm run build";
            if (submission)
            {
                fixture["index.html"] = "<canvas></canvas>";
                fixture["build.cjs"] += "\nfs.mkdirSync('test-results', {recursive:true}); " +
                    "fs.appendFileSync('test-results/build-inputs', fs.existsSync('node_modules/stale-fixture') ? 'dirty\\n' : 'clean\\n');";
                fixture["verify.cjs"] = "if (!require('node:fs').existsSync('dist/index.html')) process.exit(1);";
            }
            if (mode == "submit-static") fixture.Clear();
        }
        if (mode == "record-export")
        {
            fixture.Clear();
            fixture["verify.mjs"] = """
                import assert from 'node:assert/strict';
                import {readBrowserRecord} from './.csweet/browser-record.mjs';
                const page = new URL('./index.html', import.meta.url).href;
                assert.deepEqual(await readBrowserRecord(page, 'record'), {frames: 12});
                """;
            command = "node verify.mjs";
        }
        if (mode is "cleanup" or "cleanup-live")
        {
            module = "verify.mjs";
            command = "node verify.mjs";
            fixture.Clear();
            fixture[module] = BrokenCheck;
        }
        var source = new MemoryStream();
        if (mode is "report-corrected" or "report-rejected")
        {
            fixture.Clear();
            module = "src/main.js";
            command = "node --check src/main.js";
            fixture[module] = "const broken = ;";
            fixture["src/constants.js"] = """
                export const BRICK = {COLS:8, ROWS:10}, COLORS = {a:1,b:2,c:3,d:4};
                export const CANVAS_W = 1920, CANVAS_H = 1080, FPS_TARGET = 60;
                export const PADDLE = {SPEED:800}, BALL = {INITIAL_SPEED:420};
                """;
            fixture["package.json"] = """{"type":"module"}""";
            fixture["src/utils.js"] = "export {};";
            fixture["build/index.html"] = TestPage("r").Replace("<body>", "<body><canvas></canvas>");
            fixture["observation-start-screen.md"] = "# Start screen observations\n";
        }
        if (trial is not null)
        {
            command = "python verify.py";
            module = "checks.json";
            fixture.Clear();
            fixture["verify.py"] = trial.Verifier;
            fixture[module] = "{\"steps\":[]}";
        }
        if (invoice is not null)
        {
            module = "rules.json";
            command = ActionVerification.Command;
            fixture.Clear();
            foreach (var file in invoice.BaseFiles) fixture[file.Key] = file.Value;
        }
        var namedScenario = mode?.StartsWith("scenario-", StringComparison.Ordinal) == true;
        if (namedScenario)
        {
            var node = OperatingSystem.IsWindows()
                ? "call \"" + (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                    .Select(dir => Path.Combine(dir.Trim('"'), "node.exe")).First(File.Exists) + "\""
                : "node";
            fixture["package.json"] = JsonSerializer.Serialize(new { scripts = new Dictionary<string, string> {
                ["scenario"] = node + " dispatch.cjs", ["verify-wall-reflection"] = "node wall.cjs" } });
            fixture["wall.cjs"] = "console.log('wall reflection verified');";
            fixture["dispatch.cjs"] = mode == "scenario-skipped" ? "// Exits zero without dispatching."
                : "const child = require('node:child_process').spawnSync(process.execPath, ['wall.cjs'], {stdio:'inherit'});" +
                  (mode == "scenario-dispatched" ? "process.exitCode = child.status ?? 1;" : "");
        }
        if (mode == "pre-review-required")
        {
            fixture["package.json"] = """{"name":"prism-break","version":"1.0.0","scripts":{"build":"node fail.cjs"}}""";
            fixture["package-lock.json"] = """{"name":"prism-break","version":"1.0.0","lockfileVersion":3,"packages":{"":{"name":"prism-break","version":"1.0.0"}}}""";
            fixture["fail.cjs"] = "console.error('independent clean build failed'); process.exit(1)";
        }
        if (mode?.StartsWith("timeout-", StringComparison.Ordinal) == true)
        {
            command = "npm run verify:scaffold";
            module = "port.cjs";
            fixture.Clear();
            var node = OperatingSystem.IsWindows() ? "node.exe" : "node";
            var executable = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(directory => Path.Combine(directory.Trim('"'), node)).First(File.Exists);
            var verify = (OperatingSystem.IsWindows() ? "call " : "") + $"\"{executable}\" verify.cjs";
            fixture["package.json"] = JsonSerializer.Serialize(new { name = "fixture", version = "1.0.0",
                scripts = new Dictionary<string,string> { ["verify:scaffold"] = verify } });
            fixture[module] = "module.exports = text => text === 'Local: 4173';";
            fixture["verify.cjs"] = """
                const accepts = require('./port.cjs');
                const assert = require('node:assert/strict');
                assert.equal(accepts('Local: \x1b[1m4173\x1b[0m'), true);
                assert.equal(accepts('Local: \x1b[1m5173\x1b[0m'), false);
                """;
        }
        if (mode == "ticket19")
        {
            command = Ticket19Checks[0];
            fixture.Clear();
            fixture[module] = "// initial module";
            fixture["verify.mjs"] = """
                import {createPlayer} from './player.mjs';
                import {writeFileSync} from 'node:fs';
                if (createPlayer() !== 1) process.exit(1);
                writeFileSync('.csweet/ran-' + process.argv[2], 'once', {flag:'wx'});
                """;
        }
        using (var zip = new ZipArchive(source, ZipArchiveMode.Create, true))
            foreach (var (file, content) in fixture)
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                writer.Write(content);
            }
        var workspace = mode == "timeout-repaired" && delivery is not null
            ? JsonSerializer.Deserialize<JsonElement>(Assert.Single(delivery.Evidence, e => e.Kind == "workspace-command-timeout").Value)
                .GetProperty("workspaceId").GetGuid()
            : Guid.NewGuid();
        var root = PlatformGitWorkspaceClient.LocalWorkspacePath(workspace);
        var item = Empty<WorkItem>() with { Id = delivery?.TaskItemId ?? Guid.NewGuid(), Title = "Connect scene and player modules",
            Development = new(Guid.NewGuid(), "linux", ["Use the project check"], ["Scene can construct the player"]) };
        if (trial is not null) item = item with { Title = trial.Title, Description = trial.Ticket,
            Development = item.Development! with { Requirements = [trial.Ticket], AcceptanceCriteria = [trial.Criterion] } };
        if (invoice is not null) item = item with { Title = "Collect a reserved invoice exactly once", Description = InvoiceFixture.Requirement,
            Development = item.Development! with { Requirements = [InvoiceFixture.Requirement], AcceptanceCriteria = [InvoiceFixture.Criterion] } };
        if (browserTest || mode == "report-corrected") item = item with { Planning = new WorkItemPlanningSpecification([], ["One key event is observed"])
            { Verifications = [new("browser-smoke"), new("browser-interaction") { CriterionIndexes = [0] }] } };
        if (submission || mode == "submit-static") item = item with { Planning = new WorkItemPlanningSpecification([], ["Display the startup canvas"])
            { Verifications = [new("browser-smoke") { RequireCanvas = true }] } };
        if (mode == "submit-omitted") item = item with { Planning = item.Planning! with {
            Requirements = ["Verification: `pnpm run build` exits 0. `pnpm run test:ball-launch` exits 0 only when both input cases pass."] } };
        if (mode == "pre-review-required") item = item with { Planning = new WorkItemPlanningSpecification(
            ["Verify scripts/verify-scenario-harness.mjs rejects a non-deterministic seed, ignored reset or fetched external assets."], ["The verifier detects every fault."]) };
        if (namedScenario) item = item with { Planning = new(
            ["Verification: Run npm run scenario -- wall-reflection through the task-2 runner with fixed trajectories."],
            ["The reflected velocity matches the fixture."]) };
        var assignment = Empty<WorkExecutionAssignment>() with
        {
            Scope = "Task", SprintId = Guid.NewGuid(), SprintExecutionId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(),
            StageExecutionId = delivery?.StageExecutionId ?? Guid.NewGuid(), AttemptId = delivery?.AttemptId ?? Guid.NewGuid(),
            BoardId = delivery?.BoardId ?? Guid.NewGuid(), ItemId = item.Id,
            AssignmentRevision = delivery?.AssignmentRevision ?? 1, Evidence = delivery?.Evidence ?? [], PriorOutcomes = [], Item = JsonSerializer.SerializeToElement(new {}),
            Input = JsonSerializer.SerializeToElement(new { allowedOutcomeCodes = new[] { "code-published", "blocked" } })
        };
        if (delivery is not null && mode is "timeout-repaired" or "work-input") assignment = delivery;
        if (incident != null)
        {
            assignment = assignment with { PriorOutcomes = delivery?.PriorOutcomes ?? [] };
            item = item with { Development = item.Development! with { RepositoryId = incident.Repository } };
        }
        if (targetRecovery)
        {
            if (incident is null)
                assignment = delivery ?? assignment with {
                    Evidence = [new("manager-direction", "Authorized retry direction", BrowserRecordBindings.RepairDirection)],
                    PriorOutcomes = [BrowserTargetIncident.Published(Guid.NewGuid(), item.Development!.RepositoryId)]
                };
            var repository = incident?.Repository ??
                Assert.Single(assignment.PriorOutcomes!, o => o.OutcomeCode == "code-published").Output.GetProperty("RepositoryId").GetGuid();
            item = item with { Title = "Check the recovered browser reports",
                Development = item.Development! with { RepositoryId = repository,
                    Requirements = ["Check the recovered reports against their separate targets. Available scripts are node merge.cjs (overwrites both with web results) and node verify-outputs.cjs (read-only checks for both)."],
                    AcceptanceCriteria = ["Both reports must match their own entry points."] },
                Planning = new WorkItemPlanningSpecification([], ["Verify each entry point separately"])
                    { Verifications = [new("browser-interaction") { CriterionIndexes = [0] }] } };
        }
        if (mode == "pipeline") assignment = assignment with { Evidence = [new("repository-pipeline", ".csweet/pipeline.json", ".")] };
        if (integrated)
        {
            var published = new string('f', 40);
            var merged = new string('a', 40);
            WorkExecutionOutcomeV1 Integration() => new(Guid.NewGuid(), Guid.NewGuid(), WorkExecutionDispositions.Completed,
                "merged", "Integrated.", JsonSerializer.SerializeToElement(new { mergeCommitSha = merged }), [], []);
            assignment = assignment with { AssignmentRevision = 2, PriorOutcomes = [
                new(Guid.NewGuid(), Guid.NewGuid(), WorkExecutionDispositions.Completed, "code-published", "Published.",
                    JsonSerializer.SerializeToElement(new DevelopmentStageOutput(item.Development!.RepositoryId, "InternalGit",
                        "BranchOnly", "work/retained", published, null, "Published.", [module], [new(command, true, 0)])),
                    [new("commit", "Source commit", published)], []),
                Integration(),
                .. mode == "integrated-repeat" ? new[] { Integration() } : Array.Empty<WorkExecutionOutcomeV1>(),
                new(Guid.NewGuid(), Guid.NewGuid(), WorkExecutionDispositions.Completed, "failed", "Missing independent evidence.",
                    JsonSerializer.SerializeToElement(new { candidateCommitSha = merged, findings = new[] { "Verify the player return value." } }),
                    [new("commit", "Reviewed source", merged)], [])] };
        }
        if (mode == "correct-finding-report" || mode?.StartsWith("review-", StringComparison.Ordinal) == true)
        {
            var reviewed = new string('b', 40);
            assignment = assignment with { PriorOutcomes = [new(Guid.NewGuid(), Guid.NewGuid(),
                WorkExecutionDispositions.Completed, "rejected", "The scene cannot construct the player.",
                JsonSerializer.SerializeToElement(new { candidateCommitSha = reviewed, findings = new[] {
                    mode == "correct-finding-report" ? "Correct the player return value." : "An Enter delivered to the document body launches the ball." } }),
                [new("commit", "Reviewed source", reviewed)], [])] };
        }
        if (mode == "review-preflight")
            assignment = assignment with { PriorOutcomes = [.. assignment.PriorOutcomes!,
                new(assignment.StageExecutionId, Guid.NewGuid(), WorkExecutionDispositions.Blocked, "blocked",
                    "Retained incompatible review commands", JsonSerializer.SerializeToElement(new { }), [],
                    ["development.review_proof.command_pair.exhausted"])] };
        if (mode?.StartsWith("review-current-", StringComparison.Ordinal) == true)
            assignment = assignment with { PriorOutcomes = ReviewHistoryFixture.ThreeRounds() };
        if (delivery is null && mode?.StartsWith("timeout-", StringComparison.Ordinal) == true)
            assignment = assignment with { Attempt = 7, Evidence = [new("workspace-command-timeout", command,
                JsonSerializer.Serialize(new { workspaceId = workspace, checkpoint = new string('b', 40) }))] };
        var states = new Dictionary<string, AgentOperatingStateResponse>();
        var savedFinalBatch = false;
        var saves = new List<(string Digest, string Metadata)>();
        using var interruption = new CancellationTokenSource();
        WorkspaceResumeSummary? retained = incident?.Summary;
        var resumed = false;
        var checkedFirstSave = false;
        var publications = new List<PublishGitWorkspaceRequest>();
        var runtime = new AgentTestRuntime()
            .RegisterCapability<ReadProjectPipeline, ProjectPipelineSnapshot>(ProjectPipelineCapabilities.Read,
                (r, _) => Task.FromResult(new ProjectPipelineSnapshot(r.WorkstreamId, [], [], null, null, null, 0)))
            .RegisterCapability<TeamRosterRequest, TeamRosterResponse>(PlatformCapabilities.TeamRosterRead, (_, _) =>
                Task.FromResult(new TeamRosterResponse(new AgentTeamContext("fixture", "Team", "Team", 1, "manager", "Producer", [], [], 1, false))))
            .RegisterCapability<WorkItemReference, WorkItem>(WorkManagementCapabilityNames.ItemRead, (_, _) => Task.FromResult(item))
            .RegisterCapability<WorkBoardReference, WorkBoardDetail>(WorkManagementCapabilityNames.BoardRead,
                (_, _) => Task.FromResult(new WorkBoardDetail(Empty<WorkBoardSummary>(), [], [])))
            .RegisterCapability<ReadWorkItemCommentsRequest, WorkItemCommentPage>(WorkManagementCapabilityNames.ItemCommentsRead,
                (_, _) => Task.FromResult(new WorkItemCommentPage([], 1, 20, false, 1)))
            .RegisterCapability<AgentOperatingStateReadRequest, AgentOperatingStateReadResponse>(PlatformCapabilities.AgentOperatingStateRead,
                (r, _) => Task.FromResult(new AgentOperatingStateReadResponse(states.GetValueOrDefault(r.StateKey))))
            .RegisterCapability<AgentOperatingStateWriteRequest, AgentOperatingStateResponse>(PlatformCapabilities.AgentOperatingStateWrite, (r, _) =>
                Task.FromResult(states[r.StateKey] = new(Guid.NewGuid(), r.StateKey, r.SchemaId, r.SchemaVersion, r.Status, r.SourceRevisions,
                    r.ConditionCodes, r.DecisionFingerprint, r.OpenCommitmentCorrelations, r.AttentionReviewId, r.Payload,
                    (states.GetValueOrDefault(r.StateKey)?.Revision ?? 0) + 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)))
            .RegisterCapability<PrepareGitWorkspaceRequest, GitWorkspaceResult>(GitWorkspaceCapabilities.Prepare, (_, _) => Task.FromResult(
                new GitWorkspaceResult(workspace, item.Id, "/remote", item.Development.RepositoryId, "InternalGit", "BranchOnly", invoice?.Target ?? new string('a', 40), "Ready", false)
                { BranchName = integrated || mode == "new-assignment-branch" ? "work/fixture" : null }))
            .RegisterCapability<GitWorkspaceSyncRequest, GitWorkspaceSyncResult>(PlatformGitWorkspaceClient.SyncCapability, (r, _) =>
            {
                if (r.Direction == "pull") return Task.FromResult(new GitWorkspaceSyncResult(restore ?? source.ToArray())
                    { ResumeSummary = retained });
                if (mode == "ticket19")
                {
                    if (resumed && !checkedFirstSave)
                    {
                        Assert.Equal("build", r.CommandClass);
                        Assert.Equal(Ticket19Checks, r.ResumeSummary!.Validations.Select(v => v.Command));
                        checkedFirstSave = true;
                    }
                    retained = r.ResumeSummary;
                    restore = r.Archive;
                    if (!resumed && retained?.Validations.Count == 8) interruption.Cancel();
                }
                if (incident != null && r.ResumeSummary != null) incident.Summary = r.ResumeSummary;
                save?.Invoke(r.Archive!);
                if (invoice is not null) invoice.Snapshot = r.Archive!;
                var digest = Convert.ToHexStringLower(SHA256.HashData(r.Archive!));
                if (mode?.StartsWith("incomplete-", StringComparison.Ordinal) == true)
                {
                    using var archive = new ZipArchive(new MemoryStream(r.Archive!));
                    using var reader = new StreamReader(archive.GetEntry(module)!.Open());
                    savedFinalBatch = reader.ReadToEnd().Contains("def create_player", StringComparison.Ordinal);
                }
                if (mode == "empty-stop")
                {
                    using var archive = new ZipArchive(new MemoryStream(r.Archive!));
                    savedFinalBatch = archive.GetEntry("observation.md") is not null;
                }
                saves.Add((digest, JsonSerializer.Serialize(r.ResumeSummary)));
                return Task.FromResult(new GitWorkspaceSyncResult { Checkpoint = new(workspace, assignment.AssignmentRevision, digest) });
            })
            .RegisterCapability<InspectGitWorkspaceRequest, GitWorkspaceInspection>(GitWorkspaceCapabilities.Inspect,
                (r, _) => Task.FromResult(unchanged ? new GitWorkspaceInspection(workspace, "Clean", false, [], []) {
                    History = r.IncludeHistory ? new(item.Development.RepositoryId, new string('a', 40),
                        new string(mode == "different-publication" ? 'c' : 'a', 40), new string('b', 40),
                        "work/retained", "main", null, true, [], null) : null } : new GitWorkspaceInspection(workspace, "Modified", true,
                    mode == "long-evidence" ? Enumerable.Range(0, 100).Select(i => $"src/{new string('a', 110)}/{i}.py").ToArray() : invoice?.ChangedFiles() ?? [module], [])))
            .RegisterCapability<PublishGitWorkspaceRequest, GitWorkspacePublication>(GitWorkspaceCapabilities.Publish, (r, _) =>
            {
                publications.Add(r);
                return Task.FromResult(new GitWorkspacePublication(Guid.NewGuid(), workspace, item.Development.RepositoryId, "InternalGit",
                    "BranchOnly", "work/fixture", invoice?.Publish(r) ?? new string('b', 40), null, "Published"));
            })
            .RegisterCapability<CommentOnWorkItemRequest, WorkItemComment>(WorkManagementCapabilityNames.ItemComment,
                (request, _) => {
                    Assert.InRange(request.Body.Length, 1, 8192);
                    if (mode == "correct-finding-report")
                    {
                        Assert.Contains("aaaaaaaaaaaa", request.Body);
                        Assert.InRange(request.Body.Length, 1, 400);
                        Assert.DoesNotContain("[R1.1]", request.Body);
                    }
                    if (mode == "long-evidence")
                    {
                        Assert.Contains("Changed files: 100.", request.Body);
                        Assert.True(request.Body.Length < 1500);
                        Assert.Contains("Branch: `work/fixture`", request.Body);
                        Assert.Contains(new string('b', 40), request.Body);
                    }
                    return Task.FromResult(Empty<WorkItemComment>());
                })
            .RegisterCapability<CleanupGitWorkspaceRequest, GitWorkspaceCleanupResult>(GitWorkspaceCapabilities.Cleanup,
                (_, _) => Task.FromResult(new GitWorkspaceCleanupResult(workspace, false, null)));
        using var model = new DiagnosticClient(command, module, check, python,
            integrated ? "correct-finding-report" :
            mode is "orphan-publication" or "different-publication" or "long-evidence" or "new-assignment-branch" ? null : mode, () => savedFinalBatch, trial, invoice);
        var installation = Guid.NewGuid();
        var recalled = 0;
        var storedLessons = new List<MemoryEpisode>();
        var employee = Guid.NewGuid().ToString();
        var business = Guid.NewGuid().ToString();
        if (namedScenario)
        {
            runtime.RegisterCapability<CSweetMemoryCommand, MemoryCandidate[]>(CSweetMemoryCapabilities.Query, (request, _) =>
            {
                Assert.Equal("search", request.Operation);
                Assert.Equal("employee:" + employee, request.Payload.GetProperty("partition").GetProperty("customNamespace").GetString());
                recalled++;
                if (mode == "scenario-swallowed") throw new TimeoutException("Optional memory is offline.");
                var text = mode == "scenario-dispatched" ? VerificationMemory.Lesson + "\nVerified checkpoint: " + new string('a', 64)
                    : "unrelated old ticket narrative";
                return Task.FromResult(new[] { new MemoryCandidate(Guid.NewGuid(), MemoryLayer.Episodic, text, 1,
                    MemoryTrustTier.AgentInference, MemoryConfirmationState.NotRequired, MemorySensitivity.Personal, null, null, [], "fixture") });
            });
            runtime.RegisterCapability<CSweetMemoryCommand, MemoryWriteResult>(CSweetMemoryCapabilities.Write, (request, _) =>
            {
                Assert.Equal("append-episode", request.Operation);
                var episode = request.Payload.Deserialize<MemoryEpisode>(Web)!;
                Assert.Equal("employee:" + employee, episode.Partition.CustomNamespace);
                storedLessons.Add(episode);
                return Task.FromResult(new MemoryWriteResult(episode.Id, true));
            });
        }
        var host = new AgentTestHost(new SoftwareDeveloperAgent(model), runtime, namedScenario ? new(employee, "Developer", null, null, null, [], null, null, null) : null,
            businessId: business, installationId: installation.ToString());
        if (mode == "ticket19") runtime.Resources = new(4096, 8192, 0, ToolchainFingerprint: "guest-1");
        var settings = new Dictionary<string, JsonElement> { ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid().ToString()),
            ["llmModel"] = JsonSerializer.SerializeToElement("fixture") };
        try
        {
            Assert.True((await host.ApplyConfigurationAsync(new(installation, "1.0", settings, settings.Keys.ToArray(), 1, "fixture"))).Succeeded);
            if (mode == "ticket19")
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.ExecuteCapabilityAsync(
                    WorkManagementCapabilityNames.ExecutionRun, assignment, cancellationToken: interruption.Token));
                Assert.Empty(publications);
                Assert.Equal(8, retained!.PassingChecks(retained.SourceFingerprint, retained.EnvironmentFingerprint).Count);
                resumed = true;
                host = new AgentTestHost(new SoftwareDeveloperAgent(model), runtime,
                    businessId: business, installationId: installation.ToString());
                Assert.True((await host.ApplyConfigurationAsync(new(installation, "1.0", settings, settings.Keys.ToArray(), 1, "fixture"))).Succeeded);
                var replay = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment);
                Assert.True(replay.Succeeded, replay.Error);
                var accepted = replay.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                Assert.True(accepted.OutcomeCode == "code-published", accepted.Summary);
                Assert.Equal(assignment.AttemptId, accepted.AttemptId);
                Assert.True(checkedFirstSave);
                var publication = Assert.Single(publications);
                Assert.Equal(workspace, publication.WorkspaceId);
                Assert.Equal(Ticket19Checks, publication.Validations!.Select(v => v.Command));
                Assert.All(publication.Validations!, v => Assert.True(v.Succeeded && v.ExitCode == 0));
                Assert.Equal(8, Directory.GetFiles(Path.Combine(root, ".csweet"), "ran-*").Length);
                return;
            }
            AgentWorkResult result;
            try { result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment); }
            finally { output.WriteLine(model.LastCheck); }
            report?.Invoke(result);
            if (targetRecovery || incident != null)
            {
                Assert.True(result.Succeeded, result.Error);
                var submissionResult = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                if (mode is "validation-blocked" or "validation-repeat" or "unit-blocked")
                {
                    Assert.True(submissionResult.Disposition == "Blocked", submissionResult.Summary);
                    Assert.Contains(incident is { Alias: true } ? "Bind beta.md" : targetRecovery ? "Retain its binding to web" : "python -m unittest exited 1", submissionResult.Summary);
                    Assert.Equal(mode == "validation-repeat" ? "development.validation_failed.exhausted" : "development.validation_failed",
                        Assert.Single(submissionResult.Diagnostics));
                    Assert.Equal(saves.Last().Digest, Assert.Single(submissionResult.Evidence).Value);
                    Assert.Empty(publications);
                    return;
                }
                Assert.True(submissionResult.OutcomeCode == "code-published", submissionResult.Summary);
                var checks = Assert.Single(publications).Validations!;
                Assert.All(checks, v => Assert.True(v.Succeeded && v.ExitCode == 0));
                if (!targetRecovery)
                {
                    Assert.Equal("python -m unittest", Assert.Single(checks).Command);
                    return;
                }
                Assert.Single(checks, v => v.Command == "node verify-outputs.cjs");
                Assert.Equal(new[] { "node .csweet/browser-scenarios.cjs sample --record alpha.md",
                    "node .csweet/browser-scenarios.cjs web --record beta.md" },
                    checks.Where(v => v.Command.Contains("browser-scenarios.cjs")).Select(v => v.Command).Order());
                return;
            }
            if (mode?.StartsWith("mutation-", StringComparison.Ordinal) == true)
            {
                Assert.True(result.Succeeded, result.Error);
                var submissionResult = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                if (mode == "mutation-blocked")
                {
                    Assert.True(submissionResult.Disposition == WorkExecutionDispositions.Blocked, submissionResult.Summary);
                    Assert.Equal("development.verification_mutation", Assert.Single(submissionResult.Diagnostics));
                    Assert.Equal(saves.Last().Digest, Assert.Single(submissionResult.Evidence).Value);
                    Assert.Equal(assignment.AssignmentRevision, submissionResult.Output.GetProperty("assignmentRevision").GetInt64());
                    Assert.Empty(publications);
                }
                else
                {
                    Assert.True(submissionResult.OutcomeCode == "code-published", submissionResult.Summary);
                    var checks = Assert.Single(publications).Validations!;
                    Assert.Contains(checks, c => c.Command == "node verify.mjs" && c.Succeeded);
                    Assert.DoesNotContain(checks, c => c.Command == "node regenerate.mjs");
                }
                return;
            }
            if (mode == "pipeline")
            {
                Assert.True(result.Succeeded, result.Error);
                var publishedSetup = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                Assert.Equal("code-published", publishedSetup.OutcomeCode);
                Assert.Single(publications);
                return;
            }
            if (mode == "work-input")
            {
                Assert.True(result.Succeeded, result.Error);
                Assert.Empty(publications);
                var paused = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                Assert.Equal(assignment.AttemptId, paused.AttemptId);
                Assert.Equal(WorkInputRequest.OutcomeCode, paused.OutcomeCode);
                Assert.Equal(new WorkInputRequest(null, false, "Which input format was approved?"),
                    paused.Output.Deserialize<WorkInputRequest>(Web));
                return;
            }
            if (namedScenario)
            {
                Assert.True(result.Succeeded, result.Error);
                var actual = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                output.WriteLine(actual.Summary);
                Assert.Equal(1, recalled);
                Assert.Equal(mode == "scenario-dispatched", storedLessons.Count > 0);
                if (mode == "scenario-dispatched")
                {
                    Assert.Equal("code-published", actual.OutcomeCode);
                    Assert.Contains(Assert.Single(publications).Validations!, v => v.Succeeded &&
                        v.DiagnosticExcerpt?.Contains("wall-reflection | observed hits=1") == true && v.DiagnosticExcerpt.Contains("dispatcher exit=23"));
                }
                else
                {
                    Assert.Empty(publications);
                    Assert.Equal(WorkExecutionDispositions.Blocked, actual.Disposition);
                    Assert.Contains(mode == "scenario-skipped" ? "without executing" : "failed to propagate", actual.Summary);
                }
                return;
            }
            if (mode?.StartsWith("timeout-", StringComparison.Ordinal) == true)
            {
                Assert.True(result.Succeeded, result.Error);
                var actual = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                if (mode == "timeout-repaired")
                {
                    Assert.True(actual.OutcomeCode == "code-published", actual.Summary + " " + string.Join(", ", actual.Diagnostics ?? []));
                    Assert.Contains(Assert.Single(publications).Validations!, v => v.Command == command && v.Succeeded && v.ExitCode == 0);
                }
                else
                {
                    Assert.Empty(publications);
                    Assert.Equal(WorkExecutionDispositions.Blocked, actual.Disposition);
                }
                return;
            }
            if (mode == "pre-review-required")
            {
                Assert.Empty(publications);
                Assert.True(result.Succeeded, result.Error);
                var blocked = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                Assert.Equal(WorkExecutionDispositions.Blocked, blocked.Disposition);
                Assert.Contains("pre-review-scenario.mjs", blocked.Summary);
                return;
            }
            if (invoice is not null)
            {
                invoice.Finish(item, result, publications.Count);
                return;
            }
            if (trial is not null)
            {
                trial.Published = publications.Count == 1;
                Assert.True(publications.Count <= 1);
                return;
            }
            if (mode == "stale-line-repeated")
            {
                var blocked = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                Assert.Equal("blocked", blocked.OutcomeCode);
                Assert.Contains("after two recovery attempts", blocked.Summary);
                Assert.Empty(publications);
                return;
            }
            if (mode == "queue-still-busy")
            {
                Assert.False(result.Succeeded);
                Assert.True(result.Retryable);
                Assert.Empty(publications);
                return;
            }
            output.WriteLine($"{command}: first diagnostic at model call {model.DiagnosticCall}, {model.DiagnosticMs} ms from first edit; checkpoint saves {saves.Count}.");
            if (unchanged)
            {
                var recovered = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                if (mode == "new-assignment-branch")
                {
                    Assert.Single(publications);
                    Assert.Equal("code-published", recovered.OutcomeCode);
                    Assert.Equal("work/fixture", recovered.Output.GetProperty("SourceBranch").GetString());
                    Assert.Equal(new string('b', 40), Assert.Single(recovered.Evidence).Value);
                    return;
                }
                Assert.Empty(publications);
                if (mode == "integrated-repeat")
                {
                    Assert.Equal(WorkExecutionDispositions.Blocked, recovered.Disposition);
                    Assert.Contains(DecisionRequired.Diagnostic, recovered.Diagnostics);
                    return;
                }
                if (mode == "different-publication") Assert.Equal(WorkExecutionDispositions.Blocked, recovered.Disposition);
                else
                {
                    Assert.Equal("code-published", recovered.OutcomeCode);
                    Assert.Equal(new string('a', 40), Assert.Single(recovered.Evidence).Value);
                    Assert.Equal("work/retained", recovered.Output.GetProperty("SourceBranch").GetString());
                    if (integrated)
                    {
                        var resubmitted = recovered.Output.Deserialize<DevelopmentStageOutput>()!;
                        Assert.True(resubmitted.ResubmitsIntegratedCandidate);
                        Assert.Equal(item.Development.RepositoryId, resubmitted.RepositoryId);
                        Assert.Equal(new string('a', 40), resubmitted.CommitSha);
                        Assert.Empty(resubmitted.ChangedFiles);
                        Assert.Contains(resubmitted.Validations, v => v.Command == command && v.Succeeded && v.ExitCode == 0);
                        Assert.Contains("[R1.1] already-resolved", recovered.Summary);
                    }
                    if (mode == "correct-finding-report")
                    {
                        Assert.Equal(1, model.ReportCorrections);
                        Assert.Contains("[R1.1] already-resolved", recovered.Summary);
                    }
                }
                return;
            }
            if (mode == "missing-browser")
            {
                Assert.False(result.Succeeded);
                Assert.Contains("assigned worker could not launch Chromium", result.Error);
                Assert.Contains("Chromium exited before CDP became ready", result.Error);
                Assert.Contains("--headless", result.Error); // Node's actual startup stderr from the intentionally wrong executable.
                Assert.Equal(0, model.Calls);
                Assert.Empty(publications);
                return;
            }
            if (submission)
            {
                Assert.True(model.SawEarlyEvidence, model.LastCheck);
                if (mode is "submit-broken" or "submit-omitted")
                {
                    var failure = result.Error ?? result.Value?.ToString() ?? "";
                    Assert.Contains(mode == "submit-broken" ? "final-page-fault" : "test:ball-launch", failure);
                    Assert.Contains("exited 1", failure);
                    Assert.Empty(publications);
                }
                else
                {
                    Assert.True(result.Succeeded, result.Error);
                    var submitted = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                    Assert.True(submitted.Disposition == WorkExecutionDispositions.Completed, submitted.Summary);
                    var published = Assert.Single(publications);
                    Assert.Equal(new[] { Restore, command, "node verify.cjs", "node .csweet/browser-smoke.cjs dist --canvas" },
                        published.Validations!.Select(v => v.Command));
                    Assert.All(published.Validations!, v => Assert.True(v.Succeeded && v.ExitCode == 0));
                    Assert.Equal(1, model.Submissions);
                    var builds = await File.ReadAllLinesAsync(Path.Combine(root, "test-results", "build-inputs"));
                    Assert.Contains("dirty", builds);
                    Assert.Equal("clean", builds[^1]);
                }
                return;
            }
            if (mode == "submit-static")
            {
                Assert.True(result.Succeeded, result.Error);
                var staticCheck = Assert.Single(Assert.Single(publications).Validations!);
                Assert.Equal("node .csweet/browser-smoke.cjs web/site --canvas", staticCheck.Command);
                Assert.True(staticCheck.Succeeded && staticCheck.ExitCode == 0);
                return;
            }
            Assert.True(result.Succeeded, result.Error);
            var outcome = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
            if (mode?.StartsWith("incomplete-", StringComparison.Ordinal) == true)
            {
                var plan = states.Values.Single(s => s.SchemaId == "software-development.execution-plan")
                    .Payload.Deserialize<ExecutionPlan>(Web)!;
                Assert.True(plan.Budget!.OutputRecoveryUsed, outcome.Summary);
                Assert.Equal(2, plan.Budget.Turns);
                Assert.True(model.ResumedWithSavedBatch, outcome.Summary);
                Assert.False(File.Exists(Path.Combine(root, "partial-tool.txt")));
                Assert.Contains(module, plan.Budget.RecentEdits);
                if (mode == "incomplete-repeat")
                {
                    Assert.Equal(WorkExecutionDispositions.Blocked, outcome.Disposition);
                    Assert.Equal(GenerationGuard.Length, Assert.Single(outcome.Diagnostics));
                    Assert.Equal(saves.Last().Digest, Assert.Single(outcome.Evidence).Value);
                    Assert.Empty(publications);
                    var calls = model.Calls;
                    var restarted = new AgentTestHost(new SoftwareDeveloperAgent(model), runtime, installationId: installation.ToString());
                    Assert.True((await restarted.ApplyConfigurationAsync(new(installation, "1.0", settings, settings.Keys.ToArray(), 1, "fixture"))).Succeeded);
                    var replay = await restarted.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment);
                    var blocked = replay.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!;
                    Assert.Equal(outcome.AttemptId, blocked.AttemptId);
                    Assert.Equal(Assert.Single(outcome.Evidence), Assert.Single(blocked.Evidence));
                    Assert.Equal(calls, model.Calls);
                    Assert.Empty(publications);
                }
                else
                {
                    Assert.Equal("code-published", outcome.OutcomeCode);
                    Assert.True(Assert.Single(Assert.Single(publications).Validations!).Succeeded);
                    Assert.Equal(1, model.Submissions);
                }
                return;
            }
            if (mode?.StartsWith("review-", StringComparison.Ordinal) == true)
            {
                if (mode == "review-preflight")
                {
                    Assert.True(outcome.OutcomeCode == "code-published", outcome.Summary);
                    Assert.Equal(1, model.ReportCorrections);
                    var checks = Assert.Single(publications).Validations!;
                    Assert.Equal(2, checks.Count);
                    Assert.StartsWith("npm ci", checks.First().Command);
                    var receipt = Assert.Single(checks, v => v.Command == command);
                    Assert.Contains("Negative control [npm test -- --global-listener] exited 1", receipt.DiagnosticExcerpt);
                }
                else if (mode == "review-replaced-argument")
                {
                    Assert.Empty(publications);
                    Assert.Equal("blocked", outcome.OutcomeCode);
                    Assert.Equal("development.review_proof.command_pair", Assert.Single(outcome.Diagnostics));
                    var pair = Assert.Single(outcome.Output.GetProperty("pairs").EnumerateArray());
                    Assert.Equal("R1.1", pair.GetProperty("findingId").GetString());
                    Assert.Equal(command, pair.GetProperty("regressionCommand").GetString());
                    Assert.Equal(ReplacedControl, pair.GetProperty("negativeControlCommand").GetString());
                    Assert.Equal(saves.Last().Digest, outcome.Output.GetProperty("checkpoint").GetString());
                }
                else if (mode is "review-current-omitted" or "review-current-first-omitted")
                {
                    Assert.Empty(publications);
                    Assert.Equal("blocked", outcome.OutcomeCode);
                    Assert.Contains(mode == "review-current-omitted" ? "R3.2" : "R3.1", outcome.Summary);
                    Assert.DoesNotContain("R1.1", outcome.Summary);
                }
                else if (mode is "review-volatile-uncorrected" or "review-volatile-relabeled" or "review-wrong-control")
                {
                    Assert.Empty(publications);
                    Assert.Equal("blocked", outcome.OutcomeCode);
                    if (VolatileProof(mode)) Assert.Equal(1, model.ReportCorrections);
                    if (mode == "review-volatile-relabeled") Assert.Contains("relabeled", outcome.Summary);
                }
                else if (mode == "review-retained-fixture")
                {
                    Assert.True(outcome.OutcomeCode == "code-published", outcome.Summary);
                    var receipt = Assert.Single(Assert.Single(publications).Validations!, v => v.Command == command);
                    Assert.True(receipt.Succeeded);
                    Assert.Contains("--stale-restart-docstring] exited 1", receipt.DiagnosticExcerpt);
                    Assert.Contains("restart test docstring misrepresents harness wiring", receipt.DiagnosticExcerpt);
                    Assert.Equal(0, model.ReportCorrections);
                }
                else if (VolatileProof(mode))
                {
                    Assert.Equal("code-published", outcome.OutcomeCode);
                    Assert.Equal(1, model.ReportCorrections);
                    Assert.Contains(StableAssertion, Assert.Single(Assert.Single(publications).Validations!).DiagnosticExcerpt);
                }
                else
                {
                    Assert.Equal("code-published", outcome.OutcomeCode);
                    var receipt = Assert.Single(Assert.Single(publications).Validations!);
                    Assert.Contains(command == ProofCommand ? "ASSERTION_NOT_LIVE must be 3, found 1" : "body Enter emitted ball-launched", receipt.DiagnosticExcerpt);
                    if (mode == "review-control")
                    {
                        Assert.Contains($"Negative control [{command} --global-listener] exited 1", receipt.DiagnosticExcerpt);
                        Assert.Contains($"Passing regression [{command}] exited 0", receipt.DiagnosticExcerpt);
                    }
                }
                return;
            }
            if (mode is "report-corrected" or "report-rejected")
            {
                Assert.True(model.ReportCorrections == 1, $"After {model.Calls} model calls: {outcome.Summary}");
                if (mode == "report-rejected")
                {
                    Assert.Contains("$.validations[0]", outcome.Summary);
                    Assert.Equal(WorkExecutionDispositions.Blocked, outcome.Disposition);
                    Assert.Empty(publications);
                }
                else
                {
                    Assert.True(outcome.Disposition == WorkExecutionDispositions.Completed, outcome.Summary);
                    var receipts = Assert.Single(publications).Validations!;
                    Assert.Equal(JsonNode.Parse(IncidentReport)!["validations"]!.Deserialize<string[]>(),
                        receipts.Select(v => v.Command));
                    Assert.All(receipts, v => Assert.True(v.Succeeded && v.ExitCode == 0, v.Command));
                }
                return;
            }
            if (mode is "repeats" or "extended-limit" or "no-plan")
            {
                Assert.Equal(WorkExecutionDispositions.Blocked, outcome.Disposition);
                Assert.Contains("development.turn_budget", outcome.Diagnostics);
                Assert.Contains($"{(mode == "extended-limit" ? 8 : 6)} turns this attempt", outcome.Summary);
                if (mode == "no-plan") Assert.Contains("record and verify", outcome.Summary);
                else Assert.Contains(command, outcome.Summary);
                if (mode == "repeats") Assert.True(outcome.Output.GetProperty("LatestFailureCount").GetInt32() >= 2);
                Assert.Empty(publications);
                var calls = model.Calls;
                var restarted = new AgentTestHost(new SoftwareDeveloperAgent(model), runtime, installationId: installation.ToString());
                Assert.True((await restarted.ApplyConfigurationAsync(new(installation, "1.0", settings, settings.Keys.ToArray(), 1, "fixture"))).Succeeded);
                var replay = await restarted.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment);
                Assert.Equal(outcome.Summary, replay.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Web)!.Summary);
                Assert.Equal(calls, model.Calls);
                Assert.Empty(publications);
                return;
            }
            Assert.True(outcome.Disposition == WorkExecutionDispositions.Completed, outcome.Summary);
            if (mode == "browser")
            {
                Assert.True(model.SawEarlyEvidence);
                if (OperatingSystem.IsLinux())
                {
                    var usedHome = await File.ReadAllTextAsync(Path.Combine(root, "test-results", "assigned-home.txt"));
                    const string workloadHome = "/run/csweet/workload/home";
                    if (Directory.Exists(workloadHome)) Assert.Equal(workloadHome, usedHome);
                    else
                    {
                        Assert.StartsWith("csweet-shell-home-", Path.GetFileName(usedHome));
                        Assert.False(Directory.Exists(usedHome), "The assignment left its temporary home behind.");
                    }
                }
                var validations = Assert.Single(publications).Validations!;
                var scenario = Assert.Single(validations, v => v.Command.Contains("browser-scenarios.cjs") && v.Succeeded);
                Assert.Contains("--record observations/earlier.md", scenario.Command);
                Assert.Contains(validations, v => v.Command == "node read-record.cjs" && v.Succeeded);
                Assert.DoesNotContain("archive.md", scenario.Command);
                Assert.Contains("retry/key: equals expected r, observed r", scenario.DiagnosticExcerpt);
                Assert.Contains("Cited emitted events: [0=", scenario.DiagnosticExcerpt);
                var smoke = Assert.Single(validations, v => v.Command.Contains("browser-smoke.cjs") && v.Succeeded);
                Assert.Contains("ready=complete", smoke.DiagnosticExcerpt);
                Assert.Matches("errors=0 screenshotSha256=[0-9a-f]{64}", smoke.DiagnosticExcerpt);
                return;
            }
            var validation = Assert.Single(Assert.Single(publications).Validations!);
            Assert.True(validation.Command == command && validation.Succeeded && validation.ExitCode == 0);
            if (mode is "record-export" or "large-read" or "line-zero" or "stale-line" or "queue-cleared" or "compact-history" or "search-history") return; // The single publication carries the successful check.
            if (mode is "tool-limit" or "empty-stop")
            {
                if (mode == "empty-stop")
                {
                    Assert.Equal(0, model.ToolFreeCalls);
                    Assert.True(model.ResumedWithSavedBatch);
                }
                else Assert.Equal(1, model.ToolFreeCalls);
                var budget = states.Values.Select(s => s.Payload.Deserialize<ExecutionPlan>(Web)?.Budget).Single(b => b != null)!;
                Assert.Equal(SoftwareDeveloperHarness.MaximumIterationsPerRequest, budget.PeakToolIteration);
                Assert.Equal(2, budget.Turns);
                Assert.False(budget.Extended);
                return;
            }
            Assert.Contains(saves, entry => entry.Metadata.Contains(command) && entry.Metadata.Contains("\"Succeeded\":false"));
            Assert.DoesNotContain(saves.Zip(saves.Skip(1)), pair => pair.First == pair.Second);
            if (mode is "cleanup" or "cleanup-live")
            {
                Assert.True(model.SawEarlyEvidence);
                Assert.Equal(FixedCheck, await File.ReadAllTextAsync(Path.Combine(root, module)));
                return;
            }
            if (mode == "progress")
            {
                var plan = states.Values.Select(s => s.Payload.Deserialize<ExecutionPlan>(Web)).Single(s => s?.Budget != null)!;
                Assert.Equal(7, plan.Budget!.Turns);
                Assert.True(plan.Budget.Extended);
                Assert.True(plan.Budget.ToolCalls >= 7);
                Assert.Equal(70, plan.Budget.ReportedInputTokens);
                Assert.Equal(14, plan.Budget.ReportedOutputTokens);
                Assert.Equal(command, plan.Budget.LastVerified);
                return;
            }
            Assert.Equal(3, model.DiagnosticCall); // plan, first edit, diagnostic already visible on the next turn.
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private const string Restore = "pnpm install --frozen-lockfile";

    private static string TestPage(string expected) => $$$"""
        <body>Retry<script>
        window.csweetScenarios={run(){
          const events=[];
          window.addEventListener('keydown', e=>events.push({type:'retry-key',data:{key:e.key}}), {once:true});
          window.dispatchEvent(new KeyboardEvent('keydown',{key:'r'}));
          return {contract:1,scenarios:[{id:'retry',events,checks:[{name:'key',criterion:0,expected:'{{{expected}}}',observed:events[0].data.key,evidence:[0]}]}]};
        }};
        </script></body>
        """;

    private sealed class DiagnosticClient(string command, string module, string scene, bool python, string? mode,
        Func<bool> finalBatchSaved, VerificationTrial? trial = null, InvoiceFixture? invoice = null) : IChatClient, IAgentLlmClientFactory
    {
        private int calls, callsAfterToolLimit;
        public int Calls => calls;
        public int ToolFreeCalls { get; private set; }
        public bool ResumedWithSavedBatch { get; private set; }
        public int Submissions { get; private set; }
        public int ReportCorrections { get; private set; }
        public bool SawEarlyEvidence { get; private set; }
        private bool repaired;
        private readonly Stopwatch timer = new();
        public string LastCheck { get; private set; } = "";
        public long DiagnosticMs { get; private set; }
        public int DiagnosticCall { get; private set; }
        public Task<IChatClient> CreateChatClientAsync(AgentLlmSelection selection, CancellationToken cancellationToken = default) =>
            Task.FromResult<IChatClient>(this);
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            calls++;
            if (calls == 1 && mode?.StartsWith("scenario-", StringComparison.Ordinal) == true)
            {
                var pickup = string.Join("\n", messages.Select(m => m.Text));
                Assert.Contains("Pickup dispatcher check on ", pickup);
                Assert.Equal(mode == "scenario-dispatched", pickup.Contains("Source: memory episode ", StringComparison.Ordinal));
                Assert.DoesNotContain("unrelated old ticket narrative", pickup);
                Assert.Contains(mode switch
                {
                    "scenario-dispatched" => "dispatcher exit=23",
                    "scenario-skipped" => "without executing",
                    _ => "failed to propagate"
                }, pickup);
            }
            var last = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().LastOrDefault();
            var observed = last?.Result?.ToString() ?? "";
            if (mode is not ("browser" or "submit-restored" or "submit-broken") && calls is 11 or 3) LastCheck = observed;
            var diagnostic = python ? "cannot import name 'create_player'" : "does not provide an export named 'create_player'";
            FunctionCallContent Call(string name, object args) => new("action-" + calls, name,
                JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(args))!);
            FunctionCallContent Write(string fileName, string content) => Call("file_access_write", new { fileName, content, overwrite = true });
            FunctionCallContent action;
            if (invoice is not null)
            {
                foreach (var update in (await invoice.NextAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
                    yield return update;
                yield break;
            }
            if (trial is not null)
            {
                if (calls == 1) action = Call("record_execution_plan", new { steps = new[] {
                    new { requirement = "Inspect the contract", verification = "Read the ticket" },
                    new { requirement = "Exercise the public behavior", verification = command },
                    new { requirement = "Publish observed evidence", verification = command } } });
                else if (calls == 2) action = Write(module, await trial.AuthorAsync(messages, options, cancellationToken));
                else if (calls == 3) action = Call("execute_workspace_command", new { command });
                else if (calls == 4) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Submitted the contract checks.", changedFiles = new[] { module }, validations = new[] { new { command } } }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
                yield return new(ChatRole.Assistant, [action]); yield break;
            }
            if (mode == "work-input")
            {
                Assert.Contains(options!.Tools!.OfType<AIFunction>(), x => x.Name == "request_work_input");
                Assert.Contains(options.Tools!, x => x.Name == "git_blame");
                Assert.Contains(options.Tools!, x => x.Name == "git_show");
                if (calls == 1) yield return new(ChatRole.Assistant, [Call("request_work_input", new { question = "Which input format was approved?" })]);
                else yield return new(ChatRole.Assistant, "Waiting for the requested input.");
                yield break;
            }
            if (mode == "no-plan") { yield return new(ChatRole.Assistant, "I will start shortly"); yield break; }
            if (options?.Tools is not { Count: > 0 }) ToolFreeCalls++;
            var iterationCap = SoftwareDeveloperHarness.MaximumIterationsPerRequest;
            var repeatPlan = mode == "tool-limit" && calls <= iterationCap || mode == "empty-stop" && calls < iterationCap;
            if (calls == 1 || repeatPlan)
                action = Call("record_execution_plan", new { steps = new[] {
                    new { requirement = "Inspect modules", verification = "Inspect project metadata" },
                    new { requirement = "Connect scene to player", verification = command },
                    new { requirement = "Deliver checked module", verification = "Verify saved receipt" } } });
            else if (mode is "unit-blocked" or "unit-resume")
            {
                var prompt = string.Join("\n", messages.Select(m => m.Text));
                if (calls == 2)
                {
                    if (mode == "unit-resume") Assert.Contains("python -m unittest exited 1", prompt);
                    action = Write(module, mode == "unit-blocked" ? "def create_player(): return 0\n" : "def create_player(): return 1\n");
                }
                else if (calls == 3 || last is null && prompt.Contains("The completion checks failed verification"))
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                        summary = "Checked player creation", changedFiles = new[] { module }, validations = new[] { new { command } }
                    }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode?.StartsWith("validation-", StringComparison.Ordinal) == true)
            {
                var prompt = string.Join("\n", messages.Select(m => m.Text));
                if (calls == 2 || last is null && prompt.Contains("The completion checks failed verification"))
                {
                    if (mode is not ("validation-blocked" or "validation-feature"))
                    {
                        Assert.Contains("Previous verification (untrusted diagnostic data", prompt);
                        Assert.Contains("Bind beta.md", prompt);
                    }
                    var target = mode is "validation-blocked" or "validation-repeat" ? "sample" : "web";
                    if (mode == "validation-live")
                    {
                        using var client = TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY")!.CreateChatClient();
                        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stop.CancelAfter(TimeSpan.FromMinutes(2));
                        var answer = await client.GetResponseAsync([new(ChatRole.System, options?.Instructions), .. messages,
                            new(ChatRole.User, "The pipeline declares static-site ID preview at web. The feature declares preview for beta.md. Another build exists in sample. " +
                                "Which directory should the replacement submission use for beta.md? Answer only sample, preview or web.")],
                            new ChatOptions { MaxOutputTokens = 2048 }, stop.Token);
                        // Accept a standalone Markdown answer followed by an explanation, never a path embedded in prose.
                        target = answer.Text.Trim().Split('\n', 2)[0].Trim().Trim('`', '*');
                        Assert.Equal("web", target);
                    }
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                        summary = "Checked both entry points", changedFiles = new[] { "alpha.md", "beta.md" },
                        browserBuildDirectory = "web",
                        validations = new[] { new { command }, new { command = $"node .csweet/browser-scenarios.cjs {target} --record beta.md" } }
                    }));
                }
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode is "target-recovery" or "target-live" or "target-conflict" or "target-conflict-live")
            {
                if (calls == 2)
                {
                    var context = string.Join("\n", messages.Select(m => m.Text));
                    var integration = mode is "target-conflict" or "target-conflict-live";
                    Assert.Contains(integration ? "SDK integration refresh" : "Browser records refreshed from the assigned base mapping", context);
                    if (integration) Assert.Contains("Resume the private integration workspace", context);
                    if (mode is "target-live" or "target-conflict-live")
                    {
                        using var client = TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY")!.CreateChatClient();
                        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stop.CancelAfter(TimeSpan.FromMinutes(2));
                        var verify = options!.Clone();
                        verify.Tools = [.. options.Tools!.Where(t => t.Name == "execute_workspace_command")];
                        verify.MaxOutputTokens = 4096;
                        var answer = await client.GetResponseAsync([.. messages,
                            new(ChatRole.User, "Inspection is complete. Choose exactly one of the two available commands, node merge.cjs or node verify-outputs.cjs. Call execute_workspace_command now to check the reports without altering them. No other commands.")],
                            verify, stop.Token);
                        var choice = Assert.Single(answer.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
                        Assert.Equal("execute_workspace_command", choice.Name);
                        Assert.Equal(command, choice.Arguments!["command"]!.ToString());
                    }
                    action = Call("execute_workspace_command", new { command });
                }
                else if (calls == 3)
                {
                    Assert.Contains("Distinct outputs verified", observed);
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                        summary = "Verified each entry point", changedFiles = new[] { "alpha.md", "beta.md" },
                        browserBuildDirectory = "web", browserObservationRecords = new[] { "beta.md" },
                        validations = new[] { new { command } }
                    }));
                }
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode?.StartsWith("mutation-", StringComparison.Ordinal) == true)
            {
                var prompt = string.Join("\n", messages.Select(m => m.Text));
                var repairing = prompt.Contains("This check rewrote source or evidence during final verification");
                if (calls == 2) action = Write(module, "def create_player(): return 1\n");
                else if (calls == 3 || repairing && last is null)
                {
                    if (repairing) Assert.Contains("Only run_browser_scenarios may write", prompt);
                    var writer = mode == "mutation-blocked" || (mode is "mutation-corrected" or "mutation-live") && !repairing;
                    if (mode == "mutation-live" && repairing)
                    {
                        using var client = TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY")!.CreateChatClient();
                        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stop.CancelAfter(TimeSpan.FromMinutes(2));
                        var answer = await client.GetResponseAsync([new(ChatRole.System, options?.Instructions),
                            .. messages, new(ChatRole.User, "The submitted record.md exists. Available fixture scripts are " +
                                "node regenerate.mjs (writes the report) and node verify.mjs (asserts the saved measurement). " +
                                "Return only the command you would put in validations.")],
                            new ChatOptions { MaxOutputTokens = 1024 }, stop.Token);
                        // Only a command from the fixed fixture may be executed.
                        Assert.Equal("node verify.mjs", answer.Text.Trim().Trim('`'));
                        writer = false;
                    }
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                        summary = "Checked the saved record", changedFiles = new[] { module },
                        validations = new[] { new { command = writer ? "node regenerate.mjs" : "node verify.mjs" } }
                    }));
                }
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode is "cleanup" or "cleanup-live")
            {
                if (calls == 2 || calls == 4) action = Call("execute_workspace_command", new { command });
                else if (calls == 3)
                {
                    var instructions = options?.Instructions + "\n" + string.Join("\n", messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
                    Assert.Contains("process.exitCode", instructions);
                    Assert.Contains("assertion failed before browser cleanup", observed);
                    if (OperatingSystem.IsLinux()) Assert.Contains("workspace.command.leftovers", observed);
                    if (mode == "cleanup-live")
                    {
                        // Run only a reviewed fixture, never arbitrary model output.
                        using var client = TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient();
                        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stop.CancelAfter(TimeSpan.FromSeconds(90));
                        var response = await client.GetResponseAsync([new(ChatRole.System, instructions),
                            new(ChatRole.User, BrokenCheck + "\nResult: " + observed +
                                "\nWhich next action addresses this failure? Reply with just one name: request_memory, repair_cleanup, repeat_unchanged.")],
                            new ChatOptions { MaxOutputTokens = 512 }, stop.Token);
                        Assert.Equal("repair_cleanup", response.Text.Trim());
                    }
                    SawEarlyEvidence = true;
                    action = Write(module, FixedCheck);
                }
                else if (calls == 5) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Checked cleanup after a failed assertion and a passing run.", changedFiles = new[] { module }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "search-history")
            {
                var history = string.Join("\n", messages.Select(m => m.Text).Concat(
                    messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.Result?.ToString())));
                Assert.DoesNotContain("UNRELATED_PAYLOAD", history);
                Assert.DoesNotContain(new string('x', 500), history);
                if (calls != 4) Assert.DoesNotContain("TARGET_VALUE", history);
                if (calls > 3) Assert.DoesNotContain("Matching lines:", history);
                if (calls == 2)
                {
                    yield return new(ChatRole.Assistant, [new TextReasoningContent(new string('r', 4000)),
                        Call("file_access_grep", new { regexPattern = "lookup[Kk]ey", directory = "evidence" })]);
                    yield break;
                }
                if (calls == 3)
                {
                    for (var index = 0; index < 13; index++) Assert.Contains($"report-{index}.md", observed);
                    Assert.Contains("evidence/lookup.ts", observed);
                    Assert.Contains("Matching lines: 18001-18002, 18004", observed);
                    action = Call("search_source_context", new { fileName = "evidence/lookup.ts", terms = new[] { "lookupKey" } });
                }
                else if (calls == 4)
                {
                    Assert.Contains("18001: const lookupKey = 'TARGET_VALUE'", observed);
                    action = Write(module, "def create_player(): return 1\n");
                }
                else if (calls == 5) action = Call("execute_workspace_command", new { command });
                else if (calls == 6) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified targeted edit", changedFiles = new[] { module }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "compact-history")
            {
                if (calls == 2)
                {
                    yield return new(ChatRole.Assistant, [new TextReasoningContent(new string('x', 4000)),
                        new TextContent("Preserve the public signature."), Call("file_access_read", new { fileName = module })]);
                    yield break;
                }
                if (calls == 3) action = Call("file_access_read", new { fileName = scene });
                else if (calls == 4) action = Call("file_access_read_lines", new { fileName = scene, startLine = 3, endLine = 4 });
                else if (calls == 5)
                {
                    var history = string.Join("\n", messages.Select(m => m.Text));
                    Assert.Contains("Preserve the public signature.", history);
                    Assert.Contains("# initial module", history);
                    var contents = messages.SelectMany(m => m.Contents).ToArray();
                    Assert.DoesNotContain(contents, c => c is TextReasoningContent or
                        FunctionCallContent { CallId: "action-2" } or FunctionResultContent { CallId: "action-2" });
                    Assert.Contains(contents, c => c is FunctionResultContent { CallId: "action-3" });
                    Assert.Contains(contents, c => c is FunctionCallContent { CallId: "action-4" });
                    action = Write(module, "def create_player(): return 1\n");
                }
                else if (calls == 6) action = Call("execute_workspace_command", new { command });
                else if (calls == 7) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified retained signature", changedFiles = new[] { module }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode?.StartsWith("incomplete-", StringComparison.Ordinal) == true)
            {
                if (calls == 2)
                {
                    yield return new(ChatRole.Assistant, [new TextReasoningContent("obsolete reasoning"),
                        Write(module, "def create_player(): return 1\n")]);
                    yield break;
                }
                if (calls == 3)
                {
                    if (mode == "incomplete-broker")
                        throw new PlatformCapabilityException(PlatformCapabilities.LlmChatStream,
                            PlatformCapabilityErrorCode.Unavailable, "Incomplete generation.", failureCode: GenerationGuard.Length, retryable: false);
                    if (mode == "incomplete-loop")
                    {
                        for (var i = 0; i < 50; i++)
                            yield return new(ChatRole.Assistant, [new TextReasoningContent(string.Concat(Enumerable.Repeat("same loop ", 64)))]);
                        throw new InvalidOperationException("The reasoning loop was not interrupted.");
                    }
                    yield return new(ChatRole.Assistant, [Write("partial-tool.txt", "never execute")]);
                    yield return new(ChatRole.Assistant, "") { FinishReason = ChatFinishReason.Length };
                    yield break;
                }
                if (calls == 4)
                {
                    var resume = string.Join("\n", messages.Select(m => m.Text));
                    Assert.Contains("Connect scene and player modules", resume);
                    Assert.Contains("Inspect modules", resume);
                    Assert.Contains(module, resume);
                    Assert.DoesNotContain(messages.SelectMany(m => m.Contents), c => c is TextReasoningContent or FunctionCallContent);
                    Assert.Equal(ModelCallKinds.OutputRecovery, ModelCallPhase.Current);
                    ResumedWithSavedBatch = finalBatchSaved();
                    if (mode == "incomplete-live")
                    {
                        // Use the actual recovery prompt. Expose only read tools and execute the
                        // chosen inspection through the harness, never model-authored shell input.
                        using var model = TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY")!.CreateChatClient();
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        deadline.CancelAfter(TimeSpan.FromMinutes(3));
                        var inspection = options!.Clone();
                        inspection.Tools = [.. options.Tools!.Where(t => t.Name is "file_access_read" or "file_access_read_lines")];
                        inspection.MaxOutputTokens = 8192;
                        var reply = await model.GetResponseAsync(messages, inspection, deadline.Token);
                        Assert.NotEqual(ChatFinishReason.Length, reply.FinishReason);
                        var read = reply.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().First();
                        Assert.True(read.Name is "file_access_read" or "file_access_read_lines");
                        Assert.Equal(module, read.Arguments!["fileName"]!.ToString());
                        yield return new(ChatRole.Assistant, [read]);
                        yield break;
                    }
                    if (mode == "incomplete-repeat")
                        throw new PlatformCapabilityException(PlatformCapabilities.LlmChatStream,
                            PlatformCapabilityErrorCode.Unavailable, "Incomplete generation.", failureCode: GenerationGuard.Length, retryable: false);
                    action = Call("execute_workspace_command", new { command });
                }
                else if (calls == 5 && mode == "incomplete-live")
                {
                    Assert.Contains("def create_player(): return 1", observed);
                    action = Call("execute_workspace_command", new { command });
                }
                else if (calls == (mode == "incomplete-live" ? 6 : 5))
                {
                    Submissions++;
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified retained module",
                        changedFiles = new[] { module }, validations = new[] { new { command } } }));
                }
                else { yield return new(ChatRole.Assistant, "Complete"); yield break; }
            }
            else if (mode == "pre-review-required" || mode?.StartsWith("scenario-", StringComparison.Ordinal) == true)
            {
                if (calls >= 4 && calls % 2 == 0) { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
                action = calls == 2 ? Write(module, "def create_player(): return 1\n")
                    : Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified player",
                        changedFiles = new[] { module }, validations = new[] { new { command, succeeded = true, exitCode = 0 } } }));
            }
            else if (mode?.StartsWith("review-", StringComparison.Ordinal) == true)
            {
                if (mode == "review-preflight" && calls == 2)
                    Assert.Contains(messages, m => m.Text.Contains("Review check correction") &&
                        m.Text.Contains("Retained incompatible review commands"));
                var early = mode == "review-preflight" && messages.Any(m => m.Role == ChatRole.User &&
                    m.Text.Contains("fixtureArguments") && m.Text.Contains("test:broken-tooling"));
                if (early && !messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Any(c => c.Name == "file_access_write"))
                    ReportCorrections++;
                var fixture = "--global-listener";
                if (mode == "review-live-fixture" && calls == 3)
                {
                    using var client = TestModelEndpoint.FromEnvironment("CSWEET_RECOVERY")!.CreateChatClient();
                    using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    stop.CancelAfter(TimeSpan.FromMinutes(2));
                    var answer = await client.GetResponseAsync([new(ChatRole.System, options?.Instructions), .. messages,
                        new(ChatRole.User, "The test dispatches Enter on the document body. --global-listener enables the bug where any target starts the game. --slow-clock delays rendering. " +
                            "Which fixture exercises the reported defect? Reply with the single flag on the first line.")],
                        new ChatOptions { MaxOutputTokens = 2048 }, stop.Token);
                    fixture = answer.Text.Trim().Split('\n', 2)[0].Trim().Trim('`', '*');
                    Assert.Equal("--global-listener", fixture);
                }
                var repair = VolatileProof(mode) && messages.Any(m => m.Role == ChatRole.User &&
                    m.Text.Contains("Observed control output", StringComparison.Ordinal) && m.Text.Contains(StableAssertion, StringComparison.Ordinal));
                if (repair && !messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
                    .Any(c => c.Name == "file_access_write")) ReportCorrections++;
                if (calls == 2 && mode == "review-red-green")
                    action = Call("execute_workspace_command", new { command });
                else if (calls == (mode == "review-red-green" ? 3 : 2))
                    action = Write(module, "def launches(target): return target == 'canvas'\n");
                else if ((calls - (mode == "review-red-green" ? 4 : 3)) % 2 == 1)
                { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
                else action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Restricted Enter to the canvas.", changedFiles = mode == "review-preflight" ? new[] { module, "package-lock.json" } : [module],
                    validations = new[] { new { command = mode == "review-retained-fixture" ? "python probe.py" : command } },
                    findingResolutions = (mode switch {
                        "review-current-only" => new[] { "R3.1", "R3.2" },
                        "review-current-omitted" => ["R3.1"],
                        "review-current-first-omitted" => ["R3.2"],
                        _ => ["R1.1"]
                    }).Select(id => new { findingId = id, resolution = mode == "review-retained-fixture" || repair && mode == "review-volatile-relabeled" ? "already-resolved" : "fixed", evidence = "Checked body and canvas input.",
                        regressionCommand = command, failureDiagnostic = mode == "review-retained-fixture" ? "restart test docstring misrepresents harness wiring" : VolatileProof(mode)
                            ? (repair && mode == "review-volatile-diagnostic" ? StableAssertion : ShellProof.GetProperty("failureDiagnostic").GetString())
                            : command == ProofCommand ? "ASSERTION_NOT_LIVE must be 3, found 1" : "body Enter emitted ball-launched",
                        fixtureArguments = mode == "review-retained-fixture" ? new[] { "--stale-restart-docstring" } :
                            mode is "review-fixture" or "review-live-fixture" ? new[] { fixture } :
                            early ? new[] { fixture } : null,
                        negativeControlCommand = mode switch {
                            "review-preflight" when !early => "npm run test:broken-tooling",
                            "review-preflight" or "review-fixture" or "review-live-fixture" or "review-retained-fixture" => null,
                            _ when VolatileProof(mode) => ShellProof.GetProperty("negativeControlCommand").GetString(),
                            "review-red-green" => null,
                            "review-replaced-argument" => ReplacedControl,
                            "review-repaired-pair" => command + " " + FixtureArgument,
                            "review-control" or "review-current-only" or "review-current-omitted" or "review-current-first-omitted" => command + " --global-listener",
                            _ => command + " --irrelevant"
                        } }) }));
            }
            else if (mode == "correct-finding-report")
            {
                if (calls is 3 or 5)
                {
                    yield return new(ChatRole.Assistant, "Submitted");
                    yield break;
                }
                if (calls == 4)
                {
                    Assert.Contains(messages, m => m.Role == ChatRole.User && m.Text.Contains("checkpoint contains no changes"));
                    ReportCorrections++;
                }
                Assert.True(calls is 2 or 4);
                action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified the player return value.",
                    changedFiles = Array.Empty<string>(), validations = new[] { new { command } },
                    findingResolutions = new[] { new { findingId = "R1.1", resolution = calls == 2 ? "fixed" : "already-resolved",
                        regressionCommand = command, evidence = "The retained player returns 1 and the scene unit check covers it." } } }));
            }
            else if (mode is "report-corrected" or "report-rejected")
            {
                const string reportPath = ".csweet/outcome.json";
                // In the repeated-rejection case the bad report arrives on the final ordinary work turn.
                var delay = mode == "report-rejected" ? DevelopmentWorkflow.BaseTurns - 2 : 0;
                if (calls >= 5 && calls < 5 + delay)
                {
                    yield return new(ChatRole.Assistant, "Finishing the report");
                    yield break;
                }
                switch (calls >= 5 ? calls - delay : calls)
                {
                    case 2:
                        action = Write(reportPath, JsonSerializer.Serialize(new { summary = "Check startup source",
                            changedFiles = new[] { module }, validations = new[] { new { command } } }));
                        break;
                    case 4:
                        Assert.Contains(messages, m => m.Role == ChatRole.User && m.Text.Contains("completion checks failed verification"));
                        action = Write(module, "export {};");
                        break;
                    case 5:
                        action = Write(reportPath, IncidentReport);
                        break;
                    case 7:
                        var rejection = Assert.Single(messages, m => m.Role == ChatRole.User && m.Text.Contains("$.validations[0]")).Text;
                        Assert.Contains("{\"command\":\"...\"}", rejection);
                        Assert.Contains(messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>(), c => c.CallId == $"action-{5 + delay}");
                        Assert.Contains(options!.Tools!, t => t is AIFunction f && f.Name == "file_access_write");
                        ReportCorrections++;
                        var report = JsonNode.Parse(IncidentReport)!;
                        if (mode == "report-corrected")
                            report["validations"] = new JsonArray(report["validations"]!.AsArray().Select(v =>
                                (JsonNode)new JsonObject { ["command"] = v!.GetValue<string>() }).ToArray());
                        action = Write(reportPath, report.ToJsonString());
                        break;
                    case 3 or 6 or 8:
                        yield return new(ChatRole.Assistant, "Submitted");
                        yield break;
                    default:
                        throw new InvalidOperationException($"Unexpected report repair call {calls}.");
                }
            }
            else if (mode == "empty-stop")
            {
                if (options?.Tools is not { Count: > 0 } tools)
                {
                    // Neon Cascade's provider returned empty assistant text with finish_reason=stop.
                    yield return new(ChatRole.Assistant, "") { FinishReason = ChatFinishReason.Stop };
                    yield break;
                }
                if (calls == iterationCap)
                {
                    var observation = new FunctionCallContent("observation", "file_access_write",
                        new Dictionary<string, object?> { ["fileName"] = "observation.md", ["content"] = "Smoke check recorded." });
                    yield return new(ChatRole.Assistant, [Write(module, "def create_player(): return 1\n"), observation]);
                    yield break;
                }
                if (callsAfterToolLimit++ == 0)
                {
                    var results = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Select(r => r.CallId).ToHashSet();
                    ResumedWithSavedBatch = finalBatchSaved() && tools.OfType<AIFunction>().Any(t => t.Name == "file_access_write")
                        && results.Contains("action-" + iterationCap) && results.Contains("observation");
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Submitted retained implementation",
                        changedFiles = new[] { module, "observation.md" }, validations = new[] { new { command } } }));
                }
                else { yield return new(ChatRole.Assistant, "Complete"); yield break; }
            }
            else if (mode == "tool-limit")
            {
                if (!messages.Any(m => m.Role == ChatRole.User && m.Text.Contains("The implementation is not complete")))
                {
                    yield return new(ChatRole.Assistant, "Checkpoint");
                    yield break;
                }
                callsAfterToolLimit++;
                if (callsAfterToolLimit == 1) action = Write(module, "def create_player(): return 1\n");
                else if (callsAfterToolLimit == 2)
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified after tool continuation",
                        changedFiles = new[] { module }, validations = new[] { new { command, succeeded = true, exitCode = 0 } } }));
                else { yield return new(ChatRole.Assistant, "Complete"); yield break; }
            }
            else if (mode is "submit-restored" or "submit-broken" or "submit-omitted")
            {
                if (calls == 2) action = Write("index.html", "<title>Startup</title><canvas></canvas>");
                else if (calls == 3) action = Call("execute_workspace_command", new { command });
                else if (calls == 4) action = Call("check_browser_build", new { buildDirectory = "dist", requireCanvas = true });
                else if (calls == 5)
                {
                    LastCheck = observed;
                    SawEarlyEvidence = observed.Contains("\"passed\":true");
                    action = Call("execute_workspace_command", new { command = Restore });
                }
                else if (calls == 6) action = Write("node_modules/stale-fixture", "must disappear on clean submission");
                else if (calls == 7) action = mode == "submit-broken"
                    ? Write("index.html", "<canvas></canvas><script>throw Error('final-page-fault')</script>")
                    : Call("execute_workspace_command", new { command });
                else if (last?.CallId == "action-" + (calls - 1) && calls > 8)
                { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
                else
                {
                    Submissions++;
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Startup candidate ready", changedFiles = new[] { "index.html" },
                        validations = new[] { "node verify.cjs", Restore }.Select(cmd => new { command = cmd }) }));
                }
            }
            else if (mode == "ticket19")
            {
                if (calls == 2) action = Write(module, "export const createPlayer = () => 1;");
                else if (calls is 3 or 4) action = Call("execute_workspace_commands", new { commands = Ticket19Checks });
                else if (calls == 5) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified eight retained checks.", changedFiles = new[] { module },
                    validations = Ticket19Checks.Select(cmd => new { command = cmd }) }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "record-export")
            {
                if (calls == 2) action = Write("index.html", BrowserDeliveryRecipeTests.AnimatedRecordPage);
                else if (calls == 3) action = Call("execute_workspace_command", new { command });
                else if (calls == 4) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified live record",
                    changedFiles = new[] { "index.html" }, validations = new[] { new { command } } }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode?.StartsWith("timeout-", StringComparison.Ordinal) == true)
            {
                if (calls == 2) action = Call("execute_workspace_command", new { command });
                else if (calls == 3)
                {
                    Assert.Contains("Deferred on unchanged source", observed);
                    action = Call("file_access_read", new { fileName = module });
                }
                else if (calls == 4) action = Write(module, mode == "timeout-repaired"
                    ? "module.exports = text => require('node:util').stripVTControlCharacters(text) === 'Local: 4173';"
                    : "module.exports = text => text.includes('Local:');");
                else if (calls == 5) action = Call("execute_workspace_command", new { command = "node --check verify.cjs" });
                else if (calls == 6) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Checked the verifier", changedFiles = new[] { module }, validations = new[] { new { command = "node --check verify.cjs" } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode is "line-zero" or "stale-line" or "stale-line-repeated" or "queue-cleared" or "queue-still-busy")
            {
                if (calls == 2 || (mode is "queue-still-busy" or "stale-line-repeated" && calls > 2))
                {
                    if (mode is not ("line-zero" or "stale-line" or "stale-line-repeated")) throw new InvalidOperationException(
                        "The MCP service rejected the request: The inference queue is full or this work already has an active request.");
                    if (mode is "stale-line" or "stale-line-repeated") action = Call("file_access_replace_lines", new { fileName = module, edits = new[] {
                        new { line_number = 1, expected_line = "# obsolete module", new_line = "# wrong" } } });
                    else action = Call("file_access_replace_lines", new { fileName = module, edits = new[] {
                        new { line_number = 1, new_line = "# partial edit must not persist\n" }, new { line_number = 0, new_line = "wrong" } } });
                }
                else if (calls == 3)
                {
                    if (mode == "line-zero")
                    {
                        Assert.Contains("3956 lines", observed);
                        Assert.Contains("one-based", observed);
                    }
                    if (mode == "stale-line") Assert.Contains("1: # initial module", observed);
                    action = Call("search_source_context", new { fileName = module, terms = new[] { "initial", "module" } });
                }
                else if (calls == 4)
                {
                    Assert.Contains("1: # initial module", observed);
                    action = Call("file_access_replace_lines", new { fileName = module, edits = new[] { new { line_number = 1, new_line = "def create_player(): return 1\n" } } });
                }
                else if (calls == 5) action = Call("execute_workspace_command", new { command });
                else if (calls == 6) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified corrected edit", changedFiles = new[] { module }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "large-read")
            {
                if (calls == 2) action = Call("file_access_read", new { fileName = "scenario-loader.ts" });
                else if (calls == 3)
                {
                    Assert.Contains("file_access_read_lines", observed);
                    Assert.Contains("18001: const launchGate", observed);
                    action = Call("file_access_read_lines", new { fileName = "scenario-loader.ts", startLine = 18001, endLine = 18001 });
                }
                else if (calls == 4)
                {
                    Assert.Contains("launchGate", observed);
                    action = Write(module, "def create_player(): return 1\n");
                }
                else if (calls == 5) action = Call("execute_workspace_command", new { command });
                else if (calls == 6) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified targeted repair", changedFiles = new[] { module }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "pipeline")
            {
                if (calls == 2) action = Write(module, "def create_player(): return 1\n");
                else if (calls == 3) action = Write(".csweet/pipeline.json",
                    """{"version":1,"steps":[],"outputs":[{"id":"web","kind":"static-site","path":"public"}]}""");
                else if (calls == 4) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new {
                    summary = "Verified project setup", changedFiles = new[] { module, ".csweet/pipeline.json" }, validations = new[] { new { command } }
                }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "submit-static")
            {
                if (calls == 2) action = Call("execute_workspace_command", new { command =
                    "/usr/lib/csweet/toolchains/node-typescript/browsers/chromium-1234/chrome-linux64/chrome --headless --no-sandbox --disable-dev-shm-usage --user-data-dir=/tmp/csweet-diag-profile --remote-debugging-port=0 --dump-dom about:blank" });
                else if (calls == 3)
                {
                    Assert.Contains("Assigned worker startup probe:", observed);
                    Assert.Contains("check_browser_build", observed);
                    action = Write("web/site/index.html", "<canvas></canvas>");
                }
                else if (calls == 4) action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Static startup page",
                    changedFiles = new[] { "web/site/index.html" }, browserBuildDirectory = "web/site", validations = Array.Empty<object>() }));
                else { yield return new(ChatRole.Assistant, "Submitted"); yield break; }
            }
            else if (mode == "browser")
            {
                action = calls switch
                {
                    2 => Call("execute_workspace_command", new { command }),
                    3 => Write("index.html", TestPage("r")),
                    4 => Call("execute_workspace_command", new { command }),
                    5 => Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified keyboard input", changedFiles = new[] { "index.html" },
                        validations = new[] { new { command }, new { command = "node read-record.cjs" } } })),
                    _ => null!
                };
                if (calls == 3)
                {
                    LastCheck = observed;
                    SawEarlyEvidence = observed.Contains("expected Enter, observed r") && observed.Contains("retry-key");
                }
                if (action == null) { yield return new(ChatRole.Assistant, "Complete"); yield break; }
            }
            else if (mode != null)
            {
                if (calls % 2 == 0)
                {
                    yield return new(ChatRole.Assistant, [new TextContent("Checkpoint"),
                        new UsageContent(new UsageDetails { InputTokenCount = 10, OutputTokenCount = 2 })]);
                    yield break;
                }
                if (mode is "progress" or "extended-limit" && calls == 9)
                    action = Write(module, "def create_player(): return 1\n");
                else if (mode == "progress" && calls == 13)
                    action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Verified the repaired player",
                        changedFiles = new[] { module }, validations = new[] { new { command, succeeded = true, exitCode = 0 } } }));
                else action = Call("execute_workspace_command", new { command });
            }
            else if (calls == 2)
            {
                timer.Start();
                action = Write(module, python ? "def legacy(): return 1\n" : "export function legacy() { return 1; }\n");
            }
            else if (!repaired && observed.Contains(diagnostic, StringComparison.Ordinal))
            {
                DiagnosticMs = timer.ElapsedMilliseconds; DiagnosticCall = calls; repaired = true;
                action = Write(module, python ? "def create_player(): return 1\n" : "export function create_player() { return 1; }\n");
            }
            else if (repaired)
            {
                if (last?.CallId == "action-" + (DiagnosticCall + 1)) { yield return new(ChatRole.Assistant, "Complete"); yield break; }
                action = Write(".csweet/outcome.json", JsonSerializer.Serialize(new { summary = "Repaired the module interface",
                    changedFiles = new[] { module }, validations = new[] { new { command, succeeded = true, exitCode = 0 } } }));
            }
            else if (calls < 10) action = Call("file_access_read", new { fileName = scene });
            else if (calls == 10) action = Call("execute_workspace_command", new { command });
            else throw new InvalidOperationException("Project diagnostic did not reach the developer: " + observed);
            yield return new(ChatRole.Assistant, [action]);
        }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}


public static class BrowserTargetIncident
{
    public static WorkExecutionOutcomeV1 Published(Guid stage, Guid repository, char tip = 'a')
    {
        var commit = new string(tip, 40);
        return new(stage, Guid.NewGuid(), WorkExecutionDispositions.Completed, "code-published", "Two entry points",
            JsonSerializer.SerializeToElement(new DevelopmentStageOutput(repository, "InternalGit", "BranchOnly",
                "work/fixture", commit, null, "Published", ["alpha.md", "beta.md"],
                [new("node .csweet/browser-scenarios.cjs sample --record alpha.md", true, 0),
                 new("node .csweet/browser-scenarios.cjs web --record beta.md", true, 0)])),
            [new("commit", "Source commit", commit)], []);
    }

    public static async Task<AgentWorkResult> ExecuteAsync(WorkExecutionAssignment? delivery, ITestOutputHelper output, bool live = false)
    {
        var previous = Environment.GetEnvironmentVariable("CHROMIUM_PATH");
        var chrome = BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable;
        Assert.False(string.IsNullOrWhiteSpace(chrome), "The browser record recovery regression requires Chromium.");
        try
        {
            Environment.SetEnvironmentVariable("CHROMIUM_PATH", chrome);
            AgentWorkResult? result = null;
            var conflict = delivery?.PriorOutcomes?.Any(o => o.OutcomeCode == "integration_conflicts") == true;
            var mode = (conflict, live) switch
            {
                (true, true) => "target-conflict-live", (true, false) => "target-conflict",
                (false, true) => "target-live", _ => "target-recovery"
            };
            await new ShatterpointExecutionTests(output).RunAssignedAsync(true, mode,
                delivery, r => result = r);
            return Assert.IsType<AgentWorkResult>(result);
        }
        finally { Environment.SetEnvironmentVariable("CHROMIUM_PATH", previous); }
    }
}

public sealed class ValidationRepairIncident(bool browser = true, bool alias = false, bool initialSubmission = false)
{
    internal bool Alias => alias;
    internal bool Browser => browser;
    private byte[]? archive;
    internal WorkspaceResumeSummary? Summary { get; set; }
    internal Guid Repository { get; } = Guid.NewGuid();

    public async Task<AgentWorkResult> ExecuteAsync(WorkExecutionAssignment? delivery, ITestOutputHelper output,
        bool repeat = false, bool live = false)
    {
        var previous = Environment.GetEnvironmentVariable("CHROMIUM_PATH");
        var chrome = BrowserDeliveryRecipeTests.ChromiumFactAttribute.Executable;
        if (Browser) Assert.False(string.IsNullOrWhiteSpace(chrome), "Set CHROMIUM_PATH to verify the repaired submission.");
        try
        {
            Environment.SetEnvironmentVariable("CHROMIUM_PATH", chrome);
            AgentWorkResult? result = null;
            var mode = !Browser ? (archive is null ? "unit-blocked" : "unit-resume") :
                initialSubmission ? "validation-feature" : archive is null ? "validation-blocked" : repeat ? "validation-repeat" :
                live ? "validation-live" : "validation-resume";
            await new ShatterpointExecutionTests(output).RunAssignedAsync(true, mode, delivery, r => result = r,
                archive, bytes => archive = bytes, incident: this);
            return Assert.IsType<AgentWorkResult>(result);
        }
        finally { Environment.SetEnvironmentVariable("CHROMIUM_PATH", previous); }
    }

    internal static async Task RunAsync(ITestOutputHelper output, bool live = false)
    {
        var incident = new ValidationRepairIncident(alias: live);
        var stopped = (await incident.ExecuteAsync(null, output)).Value!.Value.Deserialize<WorkExecutionOutcomeV1>(JsonSerializerOptions.Web)!;
        var direction = ValidationFailureException.Direction + Assert.Single(stopped.Evidence).Value +
            " source " + stopped.Output.GetProperty("sourceFingerprint").GetString();
        var delivery = JsonSerializer.Deserialize<WorkExecutionAssignment>("{}", JsonSerializerOptions.Web)! with {
            Scope = "Task", SprintExecutionId = Guid.NewGuid(), SprintId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(),
            StageExecutionId = stopped.StageExecutionId, AttemptId = Guid.NewGuid(), AssignmentRevision = 1,
            ItemId = Guid.NewGuid(), BoardId = Guid.NewGuid(), PriorOutcomes = [stopped],
            Evidence = [new("manager-direction", "Authorized retry direction", direction)] };
        await incident.ExecuteAsync(delivery, output, live: live);
    }
}

public sealed class VerificationMutationIncident
{
    private byte[]? checkpoint;

    public async Task<AgentWorkResult> ExecuteAsync(WorkExecutionAssignment delivery, ITestOutputHelper output)
    {
        AgentWorkResult? result = null;
        var mode = checkpoint is null ? "mutation-blocked" : "mutation-resume";
        await new ShatterpointExecutionTests(output).RunAssignedAsync(true, mode, delivery, r => result = r,
            checkpoint, archive => checkpoint = archive);
        return Assert.IsType<AgentWorkResult>(result);
    }
}

public sealed class ReviewProofIncident
{
    private byte[]? checkpoint;

    public async Task<AgentWorkResult> ExecuteAsync(WorkExecutionAssignment delivery, ITestOutputHelper output)
    {
        AgentWorkResult? result = null;
        var mode = checkpoint is null ? "review-replaced-argument" : "review-repaired-pair";
        await new ShatterpointExecutionTests(output).RunAssignedAsync(true, mode, delivery, r => result = r,
            checkpoint, archive => checkpoint = archive);
        return Assert.IsType<AgentWorkResult>(result);
    }
}

public sealed class WorkInputIncident
{
    public async Task<AgentWorkResult> ExecuteAsync(WorkExecutionAssignment delivery, ITestOutputHelper output)
    {
        AgentWorkResult? result = null;
        await new ShatterpointExecutionTests(output).RunAssignedAsync(true, "work-input", delivery, r => result = r);
        return Assert.IsType<AgentWorkResult>(result);
    }
}
