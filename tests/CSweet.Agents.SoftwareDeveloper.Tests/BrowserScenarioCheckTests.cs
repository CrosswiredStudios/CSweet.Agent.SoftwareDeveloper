using CSweet.WorkManagement.Contracts;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.Logging.Abstractions;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

/// <summary>
/// Super Awesome Games ticket 38 (2026-11-13): a ticket declaring browser interaction now needs the shared browser
/// scenario run, judged from emitted events, before the engineer can publish.
/// </summary>
public sealed class BrowserScenarioCheckTests
{
    [Fact]
    public void Feature_build_id_must_have_one_distinct_unambiguous_site_and_unique_scenarios()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var pipeline = Path.Combine(root.CreateSubdirectory(".csweet").FullName, "pipeline.json");
            var declarations = root.CreateSubdirectory("tests/browser-scenarios").FullName;
            var target = root.CreateSubdirectory("out/docs");
            File.WriteAllText(Path.Combine(target.FullName, "index.html"), "docs");
            const string plan = """{"version":1,"steps":[],"software":[],"outputs":[{"id":"preview","kind":"static-site","path":"out/docs"}]}""";
            const string feature = """{"build":"preview","record":"report.md","id":"docs","checks":["page"],"events":["loaded"]}""";
            File.WriteAllText(Path.Combine(declarations, "a.json"), feature);
            string Target()
            {
                var targets = new List<string>();
                BrowserFeatureIndex.Read(root.FullName).Register((directory, _) => targets.Add(directory));
                return Assert.Single(targets);
            }
            Assert.Equal("preview", Target());
            File.WriteAllText(pipeline, plan.Replace("static-site", "file"));
            Assert.Equal("preview", Target());
            File.WriteAllText(pipeline, plan.Replace("out/docs", "../docs"));
            Assert.Equal("preview", Target());
            File.WriteAllText(pipeline, plan);
            Assert.Equal("out/docs", Target());
            File.WriteAllText(Path.Combine(declarations, "b.json"), feature.Replace("preview", "out/docs"));
            Assert.Throws<ArgumentException>(() => BrowserFeatureIndex.Read(root.FullName));
            File.Delete(Path.Combine(declarations, "b.json"));
            File.WriteAllText(Path.Combine(root.CreateSubdirectory("preview").FullName, "index.html"), "other");
            Assert.Throws<ArgumentException>(() => BrowserFeatureIndex.Read(root.FullName));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Feature_declarations_extend_one_capture_without_rewriting_it_or_ignoring_missing_events()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var declarations = Directory.CreateDirectory(Path.Combine(root, "tests", "browser-scenarios")).FullName;
            var json = System.Text.Json.JsonSerializer.Serialize(new {
                contract = 1, build = new string('a',64), passed = true, valid = true, problems = Array.Empty<string>(),
                scenarios = new[] { "physics", "controls" }.Select(id => new { id, passed = true,
                    checks = new[] { new { name = "expected", passed = true } }, events = new[] { new { type = "ready" } } })
            });
            var capture = "<!-- csweet:observed:begin -->\n```json\n" + json + "\n```\n<!-- csweet:observed:end -->";
            var record = Path.Combine(root, "observations.md");
            File.WriteAllText(record, capture);
            void Declare(string name, string id, string type = "ready") =>
                File.WriteAllText(Path.Combine(declarations, name + ".json"), System.Text.Json.JsonSerializer.Serialize(
                    new { build = "site", id, record = "observations.md", checks = new[] { "expected" }, events = new[] { type } }));
            Declare("one", "physics");
            Assert.Single(BrowserFeatureIndex.Read(root).Verify(root, "site", ["observations.md"]));
            Declare("two", "controls");
            Assert.Equal(2, BrowserFeatureIndex.Read(root).Verify(root, "site", ["observations.md"]).Count);
            Declare("two", "controls", "missing");
            Assert.Throws<ArgumentException>(() => BrowserFeatureIndex.Read(root).Verify(root, "site", ["observations.md"]));
            Declare("two", "physics");
            Assert.Throws<ArgumentException>(() => BrowserFeatureIndex.Read(root));
            Assert.Equal(capture, File.ReadAllText(record));
            Assert.Null(IntegrationRepair.GeneratedSides("<<<<<<< story\nprose\n=======\nnotes\n>>>>>>> task\n" + capture));
            Assert.Null(IntegrationRepair.GeneratedSides(capture.Replace(json, "<<<<<<< story\ninvalid\n=======\n" + json + "\n>>>>>>> task")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static WorkItem Ticket(IReadOnlyList<WorkItemVerificationRequirement>? verifications) =>
        System.Text.Json.JsonSerializer.Deserialize<WorkItem>("{}")! with
        {
            Planning = new WorkItemPlanningSpecification(["Chain"], ["Scene renders", "Chained hits are adjacent"]) { Verifications = verifications }
        };

    [Fact]
    public void Only_declared_interaction_requires_the_run_and_gets_the_contract_note()
    {
        var smoke = new WorkItemVerificationRequirement(WorkItemVerificationKinds.BrowserSmoke) { RequireCanvas = true };
        var interaction = new WorkItemVerificationRequirement(WorkItemVerificationKinds.BrowserInteraction) { CriterionIndexes = [1] };
        Assert.False(BrowserScenarioCheck.Required(Ticket(null)));
        Assert.False(BrowserScenarioCheck.Required(Ticket([smoke])));
        Assert.Equal("", BrowserScenarioCheck.AssignmentNote(Ticket([smoke])));
        Assert.True(BrowserScenarioCheck.Required(Ticket([smoke, interaction])));
        Assert.Contains("window.csweetScenarios", BrowserScenarioCheck.AssignmentNote(Ticket([smoke, interaction])));
    }

    [Fact]
    public async Task Only_a_passing_run_on_current_source_binds_the_receipt()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-scenarios-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "notes"));
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "app.js"), "run();");
            await File.WriteAllTextAsync(Path.Combine(root, "notes", "observation.md"), "# Record");
            var executor = new Executor();
            await using var shell = new BoundedWorkspaceShell(executor, TimeSpan.FromSeconds(2));
            var progress = new WorkspaceProgress(Guid.NewGuid(), (_, _) => Task.CompletedTask, NullLogger.Instance, workspacePath: root);
            var saves = 0;
            var scenarios = new BrowserScenarioCheck.Session(root, progress, shell, _ => { saves++; return Task.CompletedTask; });
            var smoke = new BrowserSmokeCheck.Session(root, progress, shell, _ => Task.CompletedTask);
            var conflict = await new BrowserSubmission(root, progress.Validations, shell, smoke, scenarios, false, true, [])
                .VerifyAsync(new("Two writers", [], [new("node .csweet/browser-scenarios.cjs fixture --record notes/observation.md", true, 0)])
                    { BrowserBuildDirectory = "site", BrowserObservationRecords = ["notes/observation.md"] }, default);
            Assert.Contains("exactly one browser output", Assert.Single(conflict.Validations).DiagnosticExcerpt);
            Assert.Equal(0, executor.Runs);
            var report = new SoftwareDevelopmentOutcome("Harness done", ["app.js"], [new("npm test", true, 0),
                new("run_browser_scenarios buildDirectory=dist", true, 0)]);

            var missing = scenarios.BindEvidence(report, required: true);
            Assert.Contains(missing.Validations, x => x.Command == "run_browser_scenarios" && !x.Succeeded);
            Assert.DoesNotContain(scenarios.BindEvidence(report, required: false).Validations, x => !x.Succeeded);

            var args = new Microsoft.Extensions.AI.AIFunctionArguments(new Dictionary<string, object?>
                { ["buildDirectory"] = "dist", ["observationRecords"] = new[] { "notes/observation.md" } });
            await scenarios.Tool().InvokeAsync(args);
            Assert.False(scenarios.Passed); // the runner reported failed checks
            Assert.Equal("node .csweet/browser-scenarios.cjs dist --record notes/observation.md", executor.LastCommand);
            Assert.True(File.Exists(Path.Combine(root, ".csweet", "browser-scenarios.cjs")));

            executor.ExitCode = 0;
            var generation = 0; // the real runner regenerates the record's measured section during the run
            executor.OnRun = () => File.WriteAllText(Path.Combine(root, "notes", "observation.md"), "# Record\n<!-- csweet:observed:begin -->" + ++generation);
            await scenarios.Tool().InvokeAsync(args);
            executor.OnRun = null;
            Assert.True(scenarios.Passed);
            var runs = executor.Runs;
            var receipt = new SoftwareDevelopmentOutcome("Harness done", ["app.js"], [new("node .csweet/browser-scenarios.cjs dist --record notes/observation.md", true, 0)]);
            var verified = await progress.Validations.VerifyAsync(receipt, shell, root, default);
            Assert.True(Assert.Single(verified.Validations).Succeeded);
            Assert.Equal(runs, executor.Runs); // the regenerated record does not invalidate the run's own receipt
            var bound = scenarios.BindEvidence(report, required: true);
            Assert.All(bound.Validations, x => Assert.True(x.Succeeded));
            Assert.Contains(bound.Validations, x => x.Command == "node .csweet/browser-scenarios.cjs dist --record notes/observation.md");
            Assert.DoesNotContain(bound.Validations, x => x.Command.StartsWith("run_browser_scenarios"));
            Assert.Equal(2, saves);

            await File.WriteAllTextAsync(Path.Combine(root, "app.js"), "run(); changed();");
            Assert.False(scenarios.Passed); // a later source edit needs a fresh run
            await Assert.ThrowsAnyAsync<ArgumentException>(() => scenarios.Tool().InvokeAsync(
                new Microsoft.Extensions.AI.AIFunctionArguments(new Dictionary<string, object?> { ["buildDirectory"] = "../dist" })).AsTask());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Scoped_receipts_bind_only_their_own_record_and_never_replay_markdown_commands()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var map = new BrowserRecordBindings(root.FullName);
            var targets = new Dictionary<string, HashSet<string>> { ["web"] = ["site.md"] };
            void Record(string path, string command, bool archive = false) =>
                File.WriteAllText(Path.Combine(root.FullName, path), (archive ? "<!-- csweet:observed:historical -->\n" : "") + $$"""
                    <!-- csweet:observed:begin -->
                    _Generated by the C-Sweet scenario runner. rerun `{{command}}` to regenerate it._
                    ```json
                    {"contract":1,"valid":true,"passed":true,"problems":[],"scenarios":[]}
                    ```
                    <!-- csweet:observed:end -->
                    """);
            Record("stored.md", "node .csweet/browser-scenarios.cjs fixtures --record stored.md --record stale.md");
            Record("old.md", "node .csweet/browser-scenarios.cjs old --record old.md", archive: true);
            var resolved = map.Resolve(targets);
            Assert.Equal(2, resolved.Count);
            Assert.Equal("stored.md", Assert.Single(resolved["fixtures"]));
            Assert.Equal("site.md", Assert.Single(resolved["web"]));
            var listed = map.Resolve(new(), "web", ["stored.md", "site.md"]);
            Assert.Equal("stored.md", Assert.Single(listed["fixtures"]));
            Assert.Equal("site.md", Assert.Single(listed["web"]));
            Assert.Throws<ArgumentException>(() => map.CheckWrite("web", ["stored.md"]));
            Assert.Throws<ArgumentException>(() => map.CheckWrite("web", ["old.md"]));
            Assert.Throws<ArgumentException>(() => map.Resolve(new() { ["web"] = ["stored.md"], ["fixtures"] = ["./stored.md"] }));
            Record("stored.md", "node .csweet/browser-scenarios.cjs fixtures --record unrelated.md");
            Assert.Throws<ArgumentException>(() => map.Resolve(targets));
            Record("stored.md", "node .csweet/browser-scenarios.cjs ../bad --record stored.md");
            Assert.Throws<ArgumentException>(() => map.Resolve(targets));
            Record("stored.md", "node .csweet/browser-scenarios.cjs fixtures --record stored.md && node other.cjs");
            Assert.Throws<ArgumentException>(() => map.Resolve(targets));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Only_passing_receipts_for_the_assigned_repository_and_base_can_repair_a_corrupt_header()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var map = new BrowserRecordBindings(root.FullName);
            var repository = Guid.NewGuid();
            var sha = new string('a', 40);
            var publication = new DevelopmentStageOutput(repository, "InternalGit", "BranchOnly", "topic", sha, null,
                "Two entry points", [], [new("node .csweet/browser-scenarios.cjs fixture --record stored.md", true, 0)]);
            map.Remember(publication, Guid.NewGuid(), sha);
            map.Remember(publication, repository, new string('b', 40));
            map.Remember(publication with { Validations = [publication.Validations[0] with { ExitCode = 1 }] }, repository, sha);
            map.CheckWrite("web", ["stored.md"]);
            map.Remember(publication, repository, sha);
            Assert.Throws<ArgumentException>(() => map.CheckWrite("web", ["stored.md"]));
            map.CheckWrite("fixture", ["stored.md"]);
        }
        finally { root.Delete(true); }
    }

    private sealed class Executor : ShellExecutor
    {
        internal int ExitCode = 1;
        internal int Runs;
        internal string LastCommand = "";
        internal Action? OnRun;
        public override Task<ShellResult> RunAsync(string command, CancellationToken cancellationToken = default)
        { Runs++; LastCommand = command; OnRun?.Invoke(); return Task.FromResult(new ShellResult("observed scenario result", "", ExitCode, TimeSpan.Zero, false)); }
        public override Microsoft.Extensions.AI.AIFunction AsAIFunction(string name = "run_shell", string? description = null, bool requireApproval = true) => throw new NotSupportedException();
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
