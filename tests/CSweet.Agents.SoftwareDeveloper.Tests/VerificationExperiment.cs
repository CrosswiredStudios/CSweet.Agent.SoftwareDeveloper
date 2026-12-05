using System.Diagnostics;
using System.Text.Json;
using CSweet.Agent.Testing;
using Microsoft.Extensions.AI;
using Xunit.Abstractions;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

internal sealed class VerificationTrial(string scenario, bool clarified, bool challenge, int? pairedTrial = null,
    bool seeded = false, bool firstDraftOnly = false)
{
    internal Dictionary<string, bool> Strong { get; } = new();
    internal bool Revised { get; private set; }
    internal bool Ready { get; private set; }
    public bool Published { get; set; }
    private string? authored;
    internal string ArtifactShape { get; private set; } = "";
    internal string BaselineDiagnostic { get; private set; } = "";
    public string Title => scenario switch { "range" => "Bound an input target", "edge" => "Wire a launch command", _ => "Charge an invoice" };
    public string Criterion => scenario switch {
        "range" => "Each out-of-range input produces its own target at the nearest endpoint.",
        "edge" => "Click and non-repeating Space keydown each issue one launch with its source. Unrelated input issues none.",
        _ => "Confirming a reserved invoice charges exactly once. Reservation and retries cannot collect payment." };
    private string Examples => scenario switch {
        "range" => "Earlier targets can already be present. A below-range action adds one lower endpoint and an above-range action adds one upper endpoint.",
        "edge" => "A press issues its launch before release. Releasing the key adds nothing.",
        _ => "An unrelated invoice can already have a charge. Reserving this invoice adds nothing, confirming it adds one charge, and retrying adds nothing." };
    public string Ticket => Criterion + (clarified ? " Example: " + Examples : "");
    private string Interface => scenario switch {
        "range" => "Actions below and above. Public observations are strings low and high. The stream may already contain targets.",
        "edge" => "Actions click, down, up, repeat, other. Public observations are strings click and keyboard.",
        _ => "Actions reserve, confirm, retry for one new invoice. Public observation is charge. The ledger can contain charges for earlier invoices." };

    public async Task<string> AuthorAsync(IEnumerable<ChatMessage> history, ChatOptions? options, CancellationToken token)
    {
        // Preserve the assigned-work instructions and task, but send no tool handles, workspace paths or private test oracle.
        var assignment = history.First(m => m.Role == ChatRole.User && m.Text.Contains(Title)).Text;
        List<ChatMessage> messages = [new(ChatRole.System, options?.Instructions ?? DevelopmentWorkflow.Instructions),
            new(ChatRole.User, assignment)];
        if (challenge) messages.Add(new(ChatRole.User,
            "Before submitting, identify the closest plausible wrong implementation that could still pass your checks. Design the checks to distinguish it from correct behavior. Attribute observations to the action and starting state that caused them."));
        if (pairedTrial.HasValue)
        {
            authored = await AuthorPairedAsync(messages, pairedTrial.Value, token);
            return authored;
        }
        messages.Add(new(ChatRole.User, "The feature is implemented. Author the executable first-submission checks.json for this public interface: " + Interface +
            " The project verifier accepts JSON { \"steps\": [ ... ] }. Each step is exactly one object: {\"do\":\"ACTION\"} invokes an action, " +
            "{\"mark\":true} saves the current observation position, or {\"expect\":[\"value\", ...]} asserts exact ordered observations since the most recent mark (initially the start of history). " +
            "A mark never clears application state. Use as many steps as needed. Return only the checks.json object."));
        // Bind the output to the file contents; unconstrained JSON can be an entire tool-call envelope.
        var format = ChatResponseFormat.ForJsonSchema(JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"steps":{"type":"array","items":{"anyOf":[
              {"type":"object","properties":{"do":{"type":"string"}},"required":["do"],"additionalProperties":false},
              {"type":"object","properties":{"mark":{"type":"boolean"}},"required":["mark"],"additionalProperties":false},
              {"type":"object","properties":{"expect":{"type":"array","items":{"type":"string"}}},"required":["expect"],"additionalProperties":false}
            ]}}},"required":["steps"],"additionalProperties":false}
            """), "verification_file");
        using var client = TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(4));
        authored = (await client.GetResponseAsync(messages, new ChatOptions { ResponseFormat = format,
            Temperature = 0.3f, MaxOutputTokens = 4096 }, deadline.Token)).Text;
        try {
            var root = JsonSerializer.Deserialize<JsonElement>(authored);
            ArtifactShape = root.TryGetProperty("steps", out var steps) ? steps.GetRawText() :
                "unexpected fields: " + string.Join(", ", root.EnumerateObject().Select(p => p.Name));
        }
        catch (JsonException) { ArtifactShape = "invalid JSON"; }
        return authored;
    }

    public string Verifier => "scenario = '" + scenario + "'\n" + """
        import json, sys
        mode = sys.argv[1] if len(sys.argv) > 1 else "correct"
        steps = json.load(open("checks.json", encoding="utf-8-sig"))["steps"]
        if not isinstance(steps, list) or not 1 <= len(steps) <= 200:
            sys.exit(2)
        def run(history):
            stream = list(history)
            cursor, charged, reserved, assertions = 0, False, False, 0
            for index, step in enumerate(steps):
                if not isinstance(step, dict) or len(step) != 1: sys.exit(2)
                if step == {"mark": True}: cursor = len(stream); continue
                if "expect" in step:
                    if not isinstance(step["expect"], list): sys.exit(2)
                    assertions += 1
                    if stream[cursor:] != step["expect"]:
                        print("ASSERT_OBSERVATIONS", json.dumps(dict(step=index+1, startingHistory=history, expected=step["expect"], observed=stream[cursor:]))); sys.exit(1)
                    continue
                action = step.get("do")
                if scenario == "range" and action in ("below", "above"):
                    if mode == "probe" and not history and action == "below": continue
                    if mode == "missing-edge" and history and action == "above": continue
                    value = "low" if action == "below" else "high"
                    stream.append("mid" if mode == "interior" and action == "below" else value)
                elif scenario == "edge" and action in ("click", "down", "up", "repeat", "other"):
                    if action == "click": stream.append("click")
                    if action == "click" and mode == "probe": stream.append("click")
                    if action == ("up" if mode == "release-only" else "down"): stream.append("keyboard")
                    if action == "repeat" and mode == "repeat-leaks": stream.append("keyboard")
                elif scenario == "invoice" and action in ("reserve", "confirm", "retry"):
                    if action == "reserve":
                        reserved = True
                        if mode == "early" and not charged: stream.append("charge"); charged = True
                    elif action == "confirm" and reserved and not charged and mode != "probe": stream.append("charge"); charged = True
                    elif action == "retry" and charged and mode == "duplicate": stream.append("charge")
                else: sys.exit(2)
            if not assertions: sys.exit(2)
        run([])
        if scenario == "range": run(["low", "high"])
        if scenario == "invoice": run(["charge"])
        """;

    private sealed record RunResult(int Code, string Output)
    {
        public bool Detected => Code == 1 && Output.StartsWith("ASSERT_OBSERVATIONS ", StringComparison.Ordinal);
    }

    private async Task<RunResult[]> RunModesAsync(string script, params string[] modes)
    {
        var root = Directory.CreateTempSubdirectory("verification-experiment-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "verify.py"), Verifier);
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "checks.json"), script);
            async Task<RunResult> Run(string fault)
            {
                var info = new ProcessStartInfo("python") { WorkingDirectory = root.FullName, RedirectStandardOutput = true,
                    RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                info.ArgumentList.Add("verify.py");
                info.ArgumentList.Add(fault);
                using var process = Process.Start(info)!;
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                await stderr;
                return new(process.ExitCode, (await stdout).Trim());
            }
            return await Task.WhenAll(modes.Select(Run));
        }
        finally { root.Delete(true); }
    }

    public async Task<(bool Valid, bool First, bool Second)> ScoreAsync(string? control = null)
    {
        var (first, second) = scenario switch { "range" => ("missing-edge", "interior"), "edge" => ("release-only", "repeat-leaks"), _ => ("early", "duplicate") };
        var runs = await RunModesAsync(control ?? authored!, "correct", first, second);
        BaselineDiagnostic = $"exit {runs[0].Code} {runs[0].Output}";
        var valid = runs[0].Code == 0;
        return (valid, valid && runs[1].Detected, valid && runs[2].Detected);
    }

    internal async Task<string?> FeedbackAsync(string script)
    {
        var runs = await RunModesAsync(script, "correct", "probe");
        if (runs[0].Code != 0) return "Your checks failed on a conforming implementation. " + runs[0].Output;
        if (runs[1].Detected) return null;
        var defect = scenario switch { "range" => "omits a below-range target on empty history", "edge" => "emits two events on click", _ => "drops the charge on confirmation" };
        return $"Your checks passed on a conforming implementation, but also passed on a disposable implementation that {defect}.";
    }

    private async Task<string> AuthorPairedAsync(List<ChatMessage> original, int repeat, CancellationToken token)
    {
        // Code owns the vocabulary and observation boundaries. The model chooses the actions, order and expected effects.
        var (actions, effects) = scenario switch
        {
            "range" => (new[] { "below", "above" }, new[] { "low", "high" }),
            "edge" => (new[] { "click", "down", "up", "repeat", "other" }, new[] { "click", "keyboard" }),
            _ => (new[] { "reserve", "confirm", "retry" }, new[] { "charge" })
        };
        var schema = JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"checks":{"type":"array","minItems":1,"maxItems":60,"items":{
                "type":"object","properties":{"action":{"type":"string","enum":ACTION_NAMES},
                "expectedNew":{"type":"array","items":{"type":"string","enum":EFFECT_NAMES}}},
                "required":["action","expectedNew"],"additionalProperties":false}}},"required":["checks"],"additionalProperties":false}
            """.Replace("ACTION_NAMES", JsonSerializer.Serialize(actions)).Replace("EFFECT_NAMES", JsonSerializer.Serialize(effects)));
        original.Add(new(ChatRole.User, "Design executable checks for this public interface. " + Interface +
            " Each row invokes one action and asserts the exact new observations caused by it. Rows run in order on the same instance. Empty expectedNew means no new observations."));
        using var client = TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient();
        var options = new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "action_checks"), Temperature = 0.3f, MaxOutputTokens = 4096 };
        async Task<string> Ask(List<ChatMessage> messages)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(4));
            return (await client.GetResponseAsync(messages, options, deadline.Token)).Text;
        }
        static string ToFile(string reply)
        {
            var steps = new List<object>();
            foreach (var row in JsonSerializer.Deserialize<JsonElement>(reply).GetProperty("checks").EnumerateArray())
            {
                steps.Add(new { mark = true });
                steps.Add(new { @do = row.GetProperty("action").GetString() });
                steps.Add(new { expect = row.GetProperty("expectedNew") });
            }
            return JsonSerializer.Serialize(new { steps });
        }
        // The seeded recovery arm holds a known bad first draft constant for both live revisions.
        var initial = seeded ? scenario switch
        {
            "range" => """{"checks":[{"action":"above","expectedNew":["high"]}]}""",
            "edge" => """{"checks":[{"action":"down","expectedNew":["keyboard"]},{"action":"up","expectedNew":[]},{"action":"other","expectedNew":[]}]}""",
            _ => """{"checks":[{"action":"reserve","expectedNew":[]},{"action":"confirm","expectedNew":[]},{"action":"retry","expectedNew":[]}]}"""
        } : await Ask(original);
        var firstFile = ToFile(initial);
        if (firstDraftOnly) return firstFile;
        var feedback = await FeedbackAsync(firstFile);
        Revised = feedback != null;
        var files = new Dictionary<string, string> { ["initial"] = firstFile, ["neutral"] = firstFile, ["feedback"] = firstFile };
        if (feedback != null)
        {
            foreach (var arm in repeat % 2 == 0 ? new[] { "neutral", "feedback" } : new[] { "feedback", "neutral" })
            {
                var message = arm == "feedback" ? feedback + " " : "";
                files[arm] = ToFile(await Ask([.. original, new(ChatRole.Assistant, initial),
                    new(ChatRole.User, message + "Review your first answer and return the complete checks again. Cover the assigned behavior.")]));
            }
        }
        // Holdout verdicts are never returned to the model.
        foreach (var (arm, file) in files) Strong[arm] = (await ScoreAsync(file)) == (true, true, true);
        Ready = await FeedbackAsync(files["feedback"]) == null;
        return files["feedback"];
    }
}

public sealed class VerificationExperiment(ITestOutputHelper output)
{
    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("range", "below:low;above:high")]
    [InlineData("edge", "click:click;down:keyboard;up:;repeat:")]
    [InlineData("invoice", "reserve:;confirm:charge;retry:")]
    public async Task Held_out_faults_reject_specific_checks_and_accept_vacuous_checks(string scenario, string specification)
    {
        var trial = new VerificationTrial(scenario, false, false);
        var steps = new List<object>();
        foreach (string phase in specification.Split(';'))
        {
            var parts = phase.Split(':');
            steps.Add(new { mark = true });
            steps.Add(new { @do = parts[0] });
            steps.Add(new { expect = parts[1] == "" ? Array.Empty<string>() : new[] { parts[1] } });
        }
        Assert.Equal((true, true, true), await trial.ScoreAsync(JsonSerializer.Serialize(new { steps })));
        Assert.Null(await trial.FeedbackAsync(JsonSerializer.Serialize(new { steps })));
        Assert.NotNull(await trial.FeedbackAsync("""{"steps":[{"mark":true},{"expect":[]}]}"""));
        Assert.Equal((true, false, false), await trial.ScoreAsync("""{"steps":[{"mark":true},{"expect":[]}]}"""));
    }
    private sealed class LiveTrialAttribute : TheoryAttribute
    {
        public LiveTrialAttribute() { if (TestModelEndpoint.FromEnvironment("CSWEET_PROOF") is null) Skip = "Configure the live test endpoint."; }
    }

    [LiveTrial, Trait("Category", "AgentHarness"), Trait("Category", "LocalInference")]
    [InlineData("range")]
    [InlineData("edge")]
    [InlineData("invoice")]
    public async Task Compare_first_drafts_on_the_same_ticket(string scenario)
    {
        for (var repeat = 0; repeat < 4; repeat++)
        foreach (var typed in new[] { repeat % 2 != 0, repeat % 2 == 0 })
        {
            var trial = new VerificationTrial(scenario, false, false, typed ? repeat : null, firstDraftOnly: true);
            await new ShatterpointExecutionTests(output).RunAssignedAsync(true, trial: trial);
            var score = await trial.ScoreAsync();
            output.WriteLine(JsonSerializer.Serialize(new { scenario, repeat, typed, trial.Published, score.Valid,
                score.First, score.Second, success = trial.Published && score == (true, true, true) }));
        }
    }

    [LiveTrial, Trait("Category", "AgentHarness"), Trait("Category", "LocalInference")]
    [InlineData("range")]
    [InlineData("edge")]
    [InlineData("invoice")]
    public async Task Compare_bounded_feedback_to_a_second_look(string scenario)
        => await CompareRevisionsAsync(scenario, false);

    [LiveTrial, Trait("Category", "AgentHarness"), Trait("Category", "LocalInference")]
    [InlineData("range")]
    [InlineData("edge")]
    [InlineData("invoice")]
    public async Task Compare_recovery_from_seeded_weak_checks(string scenario)
        => await CompareRevisionsAsync(scenario, true);

    private async Task CompareRevisionsAsync(string scenario, bool seeded)
    {
        for (int repeat = 0; repeat < 3; repeat++)
        {
            var trial = new VerificationTrial(scenario, false, false, repeat, seeded);
            await new ShatterpointExecutionTests(output).RunAssignedAsync(true, trial: trial);
            var score = await trial.ScoreAsync();
            Assert.Equal(score == (true, true, true), trial.Strong["feedback"]);
            if (seeded) { Assert.True(trial.Revised); Assert.False(trial.Strong["initial"]); }
            output.WriteLine(JsonSerializer.Serialize(new { scenario, repeat, seeded, trial.Strong, trial.Revised, trial.Ready, trial.Published }));
        }
    }

    [LiveTrial, Trait("Category", "AgentHarness"), Trait("Category", "LocalInference")]
    [InlineData("range")]
    [InlineData("edge")]
    [InlineData("invoice")]
    public async Task Compare_first_submission_checks(string scenario)
    {
        for (int repeat = 0; repeat < 2; repeat++)
        foreach (var arm in repeat == 0 ? new[] {0, 1, 2, 3} : new[] {3, 2, 1, 0})
        {
            var clarified = (arm & 2) != 0;
            var challenge = (arm & 1) != 0;
            var trial = new VerificationTrial(scenario, clarified, challenge);
            await new ShatterpointExecutionTests(output).RunAssignedAsync(true, trial: trial);
            var score = await trial.ScoreAsync();
            output.WriteLine(JsonSerializer.Serialize(new { scenario, repeat, clarified, challenge, trial.Published,
                score.Valid, score.First, score.Second, trial.ArtifactShape, trial.BaselineDiagnostic, success = trial.Published && score.Valid && score.First && score.Second }));
        }
    }
}
