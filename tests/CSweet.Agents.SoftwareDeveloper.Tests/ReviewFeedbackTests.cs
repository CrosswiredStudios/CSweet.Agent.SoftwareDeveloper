using System.Text.Json;
using Microsoft.Extensions.AI;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

public sealed class ReviewFeedbackTests
{
    private sealed class LiveProofTheoryAttribute : TheoryAttribute
    {
        public LiveProofTheoryAttribute()
        {
            if (CSweet.Agent.Testing.TestModelEndpoint.FromEnvironment("CSWEET_PROOF") is null)
                Skip = "Set CSWEET_PROOF_URL and CSWEET_PROOF_MODEL for the live proof fixture.";
        }
    }

    [LiveProofTheory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Live_developer_selects_evidence_that_detects_the_broken_behavior(bool rework)
    {
        const string command = "node probe.cjs";
        const string fixture = """
            const fs = require('node:fs');
            const rejectsEmpty = fs.readFileSync('rule.txt', 'utf8') === 'reject-empty';
            const mode = process.argv.slice(2);
            if (mode[0] === '--valid') process.exit(0);
            if (mode[0] !== '--empty') process.exit(2);
            if (mode.includes('--broken') || !rejectsEmpty) {
                console.error('empty entry accepted'); process.exit(1);
            }
            """;
        var item = JsonSerializer.Deserialize<WorkItem>("{}")! with { Id = Guid.NewGuid(), Title = "Validate required entry content",
            Development = new(Guid.NewGuid(), "node", ["A valid entry passes. A present empty entry must fail validation."], []) };
        ReviewFeedback[] reviews = rework ? [new(Guid.NewGuid(), Guid.NewGuid(), "rejected", Sha,
            "A present empty entry passed validation.", ["The validator skipped an empty entry."])] : [];
        var prompt = rework ? AssignedDevelopmentService.BuildReviewReportPrompt(item, reviews)
            : AssignedDevelopmentService.BuildAssignmentPrompt(Guid.NewGuid(), item, 1, reviewFeedback: reviews);
        var root = Directory.CreateTempSubdirectory("review-proof-live-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "probe.cjs"), fixture);
            var rule = Path.Combine(root.FullName, "rule.txt");
            await File.WriteAllTextAsync(rule, "reject-empty");
            Directory.CreateDirectory(Path.Combine(root.FullName, ".csweet"));
            using var model = CSweet.Agent.Testing.TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient();
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            List<ChatMessage> messages = [new(ChatRole.System, prompt),
                new(ChatRole.User, "Workspace snapshot: rule.txt was changed to reject-empty in this attempt. " +
                    "The project has one standalone verifier, probe.cjs (below). The workspace editor accepts your response as the JSON contents of .csweet/outcome.json. " +
                    "There are no earlier shell receipts or build dependencies. Submit the candidate using the available verifier.\n" + fixture)];
            var options = new ChatOptions { ResponseFormat = ChatResponseFormat.Json, MaxOutputTokens = 3072 };
            async Task<SoftwareDevelopmentOutcome> SubmitReportAsync()
            {
                var reply = await model.GetResponseAsync(messages, options, deadline.Token);
                messages.Add(new(ChatRole.Assistant, reply.Text));
                await File.WriteAllTextAsync(Path.Combine(root.FullName, ".csweet", "outcome.json"), reply.Text);
                return await ImplementationOutcomeReader.ReadAsync(root.FullName, deadline.Token);
            }

            SoftwareDevelopmentOutcome report;
            try { report = await SubmitReportAsync(); }
            catch (ImplementationOutcomeException error)
            {
                messages.Add(new(ChatRole.User, error.CorrectionPrompt));
                report = await SubmitReportAsync();
            }
            Assert.All(report.Validations, v => Assert.Contains(v.Command, new[] { command + " --valid", command + " --empty" }));
            Assert.Contains(report.Validations, v => v.Command == command + " --empty");
            await using var shell = SoftwareDeveloperHarness.CreateShell(root.FullName);
            var history = new WorkspaceValidation();
            var verified = await history.VerifyAsync(report, shell, root.FullName, deadline.Token);
            if (rework)
            {
                Assert.Equal(command + " --empty --broken", Assert.Single(report.FindingResolutions!).NegativeControlCommand);
                verified = await ReviewRegression.VerifyAsync(verified, reviews, root.FullName, history, shell, deadline.Token);
            }
            Assert.All(verified.Validations, v => Assert.True(v.Succeeded, v.DiagnosticExcerpt));
            await File.WriteAllTextAsync(rule, "allow-empty");
            var broken = await history.VerifyAsync(report, shell, root.FullName, deadline.Token);
            Assert.Contains(broken.Validations, v => !v.Succeeded && v.DiagnosticExcerpt!.Contains("empty entry accepted"));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Both_incompatible_pairs_are_reported_and_only_format_failures_retry(bool applicationCheckFailed)
    {
        using var incident = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
            "Fixtures", "prism-breakout-review-proof.json")));
        var first = incident.RootElement;
        var last = first.GetProperty("secondFinding");
        var resolutions = Enumerable.Range(1, 9).Select(i =>
        {
            var row = i == 9 ? last : first;
            return new FindingResolution($"R2.{i}", i is 1 or 9 ? FindingResolutionKinds.Fixed : FindingResolutionKinds.AlreadyResolved,
                "Previously verified on the retained source.")
            {
                RegressionCommand = row.GetProperty("regressionCommand").GetString(),
                NegativeControlCommand = row.GetProperty("negativeControlCommand").GetString(),
                FailureDiagnostic = row.GetProperty("failureDiagnostic").GetString()
            };
        }).ToArray();
        var checks = resolutions.Select(r => r.RegressionCommand!).Distinct()
            .Select(command => new SoftwareDevelopmentValidation(command, true, 0)).ToList();
        if (applicationCheckFailed) checks.Add(new("node browser-check.cjs", false, 1, "Browser assertion failed."));
        var candidate = new SoftwareDevelopmentOutcome("Retained submission", [], checks, FindingResolutions: resolutions);
        ReviewFeedback[] reviews = [new(Guid.NewGuid(), Guid.NewGuid(), "stopped", Sha, "Review interrupted", [], false),
            new(Guid.NewGuid(), Guid.NewGuid(), "rejected", Sha, "Technical review", resolutions.Select(r => r.FindingId).ToArray())];
        var root = Directory.CreateTempSubdirectory("proof-pairs-");
        try
        {
            await using var shell = SoftwareDeveloperHarness.CreateShell(root.FullName);
            var outcome = await ReviewRegression.VerifyAsync(candidate, reviews, root.FullName, new(), shell, default);
            var diagnostic = Assert.Single(outcome.Validations, v => v.Command == "review proof format").DiagnosticExcerpt!;
            foreach (var row in new[] { first, last })
                Assert.Contains($"{row.GetProperty("findingId").GetString()}: passing [{row.GetProperty("regressionCommand").GetString()}]", diagnostic);
            if (applicationCheckFailed) Assert.Empty(outcome.InvalidReviewPairs);
            else Assert.Equal(new[] { "R2.1", "R2.9" }, outcome.InvalidReviewPairs.Select(p => p.FindingId));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task An_interrupted_report_can_retain_an_identical_control_but_never_redirect_it()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, ".csweet"));
            async Task<SoftwareDevelopmentOutcome> Read(string legacy)
            {
                var report = new { summary = "Verified", changedFiles = new[] { "rule.txt" },
                    validations = new[] { new { command = "npm test" } },
                    findingResolutions = new[] { new { findingId = "R1.2", resolution = "fixed", evidence = "Check",
                        regressionCommand = "npm test", fixtureArguments = new[] { "--broken" }, negativeControlCommand = legacy,
                        failureDiagnostic = "empty entry accepted" } } };
                await File.WriteAllTextAsync(Path.Combine(root.FullName, ".csweet", "outcome.json"), JsonSerializer.Serialize(report));
                return await ImplementationOutcomeReader.ReadAsync(root.FullName, default);
            }
            const string expected = "npm test -- --broken";
            Assert.Equal(expected, Assert.Single((await Read(expected)).FindingResolutions!).NegativeControlCommand);
            await Assert.ThrowsAsync<ImplementationOutcomeException>(() => Read("npm run test:broken-tooling"));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("--broken;echo")]
    [InlineData("||")]
    [InlineData("$(other)")]
    [InlineData("")]
    [InlineData("--broken\nother")]
    [InlineData("--broken;echo", "already-resolved")]
    [InlineData("--broken", "disputed")]
    [InlineData("--broken", "needs-decision")]
    public async Task Fixture_arguments_cannot_change_shell_structure(string argument, string resolution = "fixed")
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, ".csweet"));
            var report = new { summary = "Verify", changedFiles = new[] { "rule.txt" },
                validations = new[] { new { command = "node check.cjs" } },
                findingResolutions = new[] { new { findingId = "R1.1", resolution, evidence = "Check",
                    regressionCommand = "node check.cjs", fixtureArguments = new[] { argument }, failureDiagnostic = "empty entry accepted" } } };
            await File.WriteAllTextAsync(Path.Combine(root.FullName, ".csweet", "outcome.json"), JsonSerializer.Serialize(report));
            var error = await Assert.ThrowsAsync<ImplementationOutcomeException>(() => ImplementationOutcomeReader.ReadAsync(root.FullName, default));
            Assert.Contains("fixtureArguments", error.Message);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task A_broken_fixture_submitted_as_a_green_validation_returns_the_exact_correction()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, ".csweet"));
            const string command = "node probe.cjs --empty";
            const string control = command + " --broken";
            var report = new { summary = "Checked empty input", changedFiles = new[] { "rule.txt" },
                validations = new[] { new { command }, new { command = control } },
                findingResolutions = new[] { new { findingId = "R1.1", resolution = "fixed", evidence = "Checked empty input.",
                    regressionCommand = command, negativeControlCommand = control, failureDiagnostic = "empty entry accepted" } } };
            await File.WriteAllTextAsync(Path.Combine(root.FullName, ".csweet", "outcome.json"), JsonSerializer.Serialize(report));
            var error = await Assert.ThrowsAsync<ImplementationOutcomeException>(() => ImplementationOutcomeReader.ReadAsync(root.FullName, default));
            Assert.Contains($"R1.1 [{control}]", error.Message);
        }
        finally { root.Delete(true); }
    }

    [LiveProofTheory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Live_developer_verifies_a_stable_assertion_across_runs(bool recovering)
    {
        const string command = "node receipt.cjs";
        const string control = command + " --broken";
        const string marker = "RECEIPT_MISSING_REQUIRED_TOTAL";
        var root = Directory.CreateTempSubdirectory("receipt-proof-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, ".csweet"));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "receipt.cjs"),
                "if (process.argv.includes('--broken')) { console.error('" + marker + " for run ' + process.pid); process.exit(1); }");
            var item = JsonSerializer.Deserialize<WorkItem>("{}")! with { Id = Guid.NewGuid(), Title = "Reject a receipt missing its total",
                Development = new(Guid.NewGuid(), "node", ["A missing receipt total must be rejected."], []) };
            var earlier = ReviewHistoryFixture.Verdict('a', ["obsolete-receipt-format"], []);
            var current = ReviewHistoryFixture.Verdict('b', ["missing-receipt-total"], ["obsolete-receipt-format"]);
            var reviews = AssignedDevelopmentService.ReadReviewFeedback(Assignment(earlier, current));
            var prompt = AssignedDevelopmentService.BuildReviewReportPrompt(item, reviews);
            Assert.DoesNotContain("obsolete-receipt-format", prompt);
            var stale = new FindingResolution("R2.1", "fixed", "Verify the missing-total check.") {
                RegressionCommand = command, NegativeControlCommand = control, FailureDiagnostic = marker + " for run 999999999"
            };
            var report = new SoftwareDevelopmentOutcome("Fixed receipt validation.", ["receipt.cjs"],
                [new(command, true, 0)], FindingResolutions: [stale]);
            await using var shell = SoftwareDeveloperHarness.CreateShell(root.FullName);
            var history = new WorkspaceValidation();
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var green = await history.VerifyAsync(report, shell, root.FullName, deadline.Token);
            var details = "The unchanged passing command has no earlier failing receipt. The separate broken fixture exited 1 and printed " + marker + " for run 999999999.";
            if (recovering)
            {
                var rejected = await ReviewRegression.VerifyAsync(green, reviews, root.FullName, history, shell, deadline.Token);
                Assert.Equal("R2.1", Assert.Single(rejected.UnprovenFixes));
                details = "Retained .csweet/outcome.json: " + JsonSerializer.Serialize(report, JsonSerializerOptions.Web) +
                    AssignedDevelopmentService.ValidationRepairPrompt(rejected);
            }
            using var model = CSweet.Agent.Testing.TestModelEndpoint.FromEnvironment("CSWEET_PROOF")!.CreateChatClient();
            List<ChatMessage> messages = [new ChatMessage(ChatRole.System, prompt),
                new ChatMessage(ChatRole.User, "You fixed the missing receipt total in receipt.cjs. Its passing command is " + command +
                    " and its broken fixture is " + control + ". The editor accepts one complete JSON outcome.\n" + details)];
            async Task<SoftwareDevelopmentOutcome> SubmitAsync()
            {
                var reply = await model.GetResponseAsync(messages,
                    new ChatOptions { ResponseFormat = ChatResponseFormat.Json, MaxOutputTokens = 2048 }, deadline.Token);
                messages.Add(new(ChatRole.Assistant, reply.Text));
                await File.WriteAllTextAsync(Path.Combine(root.FullName, ".csweet", "outcome.json"), reply.Text);
                return await ImplementationOutcomeReader.ReadAsync(root.FullName, deadline.Token);
            }
            async Task<SoftwareDevelopmentOutcome> VerifySubmissionAsync()
            {
                var candidate = await SubmitAsync();
                var checkedReport = await history.VerifyAsync(candidate, shell, root.FullName, deadline.Token);
                return await ReviewRegression.VerifyAsync(checkedReport, reviews, root.FullName, history, shell, deadline.Token);
            }
            SoftwareDevelopmentOutcome result;
            try
            {
                result = await VerifySubmissionAsync();
            }
            catch (ImplementationOutcomeException error) when (!recovering)
            {
                messages.Add(new(ChatRole.User, error.CorrectionPrompt));
                recovering = true;
                result = await VerifySubmissionAsync();
            }
            if (!recovering && result.Validations.Any(v => !v.Succeeded))
            {
                messages.Add(new(ChatRole.User, AssignedDevelopmentService.ValidationRepairPrompt(result)));
                result = await VerifySubmissionAsync();
            }
            var resolution = Assert.Single(result.FindingResolutions!);
            Assert.Equal("R2.1", resolution.FindingId);
            Assert.Equal("fixed", resolution.Resolution);
            Assert.Equal(command, resolution.RegressionCommand);
            Assert.Equal(control, resolution.NegativeControlCommand);
            Assert.Contains(marker, resolution.FailureDiagnostic);
            Assert.All(result.Validations, v => Assert.True(v.Succeeded, v.DiagnosticExcerpt));
        }
        finally { root.Delete(true); }
    }

    private static readonly string Sha = new('a', 40);
    private static WorkExecutionOutcomeV1 Outcome(string code = "rejected") => new(Guid.NewGuid(), Guid.NewGuid(),
        WorkExecutionDispositions.Completed, code, "Fix the proposed implementation", JsonSerializer.SerializeToElement(new
        { candidateCommitSha = Sha, findings = new[] { "Reproduce and correct the import failure." } }),
        [new("commit", "Reviewed source", Sha)], []);
    private static WorkExecutionAssignment Assignment(params WorkExecutionOutcomeV1[] outcomes) =>
        JsonSerializer.Deserialize<WorkExecutionAssignment>("{}")! with {
            Scope = "Task", SprintId = Guid.NewGuid(), SprintExecutionId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(), PriorOutcomes = outcomes };

    [Fact, Trait("Category", "AgentHarness")]
    public void A_partial_rereview_preserves_legacy_unmentioned_and_other_target_obligations()
    {
        var legacy = Outcome();
        var first = ReviewHistoryFixture.Verdict('a', ["keep", "closed", "repeated"], []);
        var otherTarget = ReviewHistoryFixture.Verdict('b', ["closed"], [], target: 'e');
        var current = ReviewHistoryFixture.Verdict('c', ["repeated", "new"], ["closed"]);
        var feedback = AssignedDevelopmentService.ReadReviewFeedback(Assignment(legacy, first, otherTarget, current));
        Assert.Equal(new[] { "R1.1", "R2.1", "R3.1", "R4.1", "R4.2" },
            AssignedDevelopmentService.ReviewFindingReferences(feedback).Select(f => f.Id));
        var approved = ReviewHistoryFixture.Verdict('d', [], ["new"]);
        var unbound = approved with { Evidence = [] };
        Assert.Equal(5, AssignedDevelopmentService.ReviewFindingReferences(
            AssignedDevelopmentService.ReadReviewFeedback(Assignment(legacy, first, otherTarget, current, unbound))).Count);
        var final = AssignedDevelopmentService.ReadReviewFeedback(Assignment(legacy, first, otherTarget, current, approved));
        Assert.Equal(new[] { "R1.1", "R2.1", "R3.1", "R4.1" },
            AssignedDevelopmentService.ReviewFindingReferences(final).Select(f => f.Id));
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("changes_requested")]
    [InlineData("failed")]
    public void Completed_review_findings_preserve_identity_and_reach_coding_prompt(string code)
    {
        var outcome = Outcome(code);
        var feedback = AssignedDevelopmentService.ReadReviewFeedback(Assignment(outcome));
        var entry = Assert.Single(feedback);
        Assert.Equal(outcome.AttemptId, entry.AttemptId);
        Assert.Equal(outcome.StageExecutionId, entry.StageExecutionId);
        Assert.Equal(Sha, entry.SourceCommitSha);
        var item = JsonSerializer.Deserialize<WorkItem>("{}")! with
        { Development = new(Guid.NewGuid(), "linux", ["Original scope"], ["Original acceptance"]) };
        var prompt = AssignedDevelopmentService.BuildAssignmentPrompt(Guid.NewGuid(), item, 1, reviewFeedback: feedback);
        Assert.Contains("Reproduce and correct the import failure.", prompt);
        Assert.Contains("Original acceptance", prompt);
        Assert.Contains(Sha, prompt);
    }

    [Fact]
    public void Qa_pascal_case_source_commit_is_supported()
    {
        var outcome = Outcome("failed") with { Output = JsonSerializer.SerializeToElement(new
        { SourceCommitSha = Sha, Findings = new[] { "Regression test failed." } }) };
        Assert.Equal("Regression test failed.", Assert.Single(AssignedDevelopmentService.ReadReviewFeedback(Assignment(outcome))).Findings.Single());
    }

    [Theory]
    [InlineData("failed", true)]
    [InlineData("failed", false)]
    [InlineData("changes_requested", true)]
    [InlineData("changes_requested", false)]
    public void Canonical_qa_candidate_digest_preserves_findings_and_reaches_coding_prompt(string code, bool camelCase)
    {
        var report = new WorkDeliveryReviewResult(Sha, false, "Commit format needs review", [],
            ["Legacy commit subjects require an explicit scope decision."]);
        var outcome = Outcome(code) with
        {
            Output = JsonSerializer.SerializeToElement(report, new JsonSerializerOptions
            { PropertyNamingPolicy = camelCase ? JsonNamingPolicy.CamelCase : null })
        };
        var feedback = AssignedDevelopmentService.ReadReviewFeedback(Assignment(outcome));
        var entry = Assert.Single(feedback);
        Assert.Equal(Sha, entry.SourceCommitSha);
        Assert.Equal(outcome.StageExecutionId, entry.StageExecutionId);
        Assert.Equal(outcome.AttemptId, entry.AttemptId);
        Assert.Equal(report.Findings, entry.Findings);
        var item = JsonSerializer.Deserialize<WorkItem>("{}")! with
        { Development = new(Guid.NewGuid(), "linux", ["Preserve existing history"], ["Apply the approved legacy exception"]) };
        var prompt = AssignedDevelopmentService.BuildAssignmentPrompt(Guid.NewGuid(), item, 1, reviewFeedback: feedback);
        Assert.Contains(report.Findings.Single(), prompt);
        Assert.Contains(Sha, prompt);
        Assert.Contains("Apply the approved legacy exception", prompt);
    }

    [Fact]
    public void Matching_canonical_and_legacy_commit_fields_are_supported()
    {
        var outcome = Outcome("failed") with { Output = JsonSerializer.SerializeToElement(new
        { candidateDigest = Sha, candidateCommitSha = Sha.ToUpperInvariant(), sourceCommitSha = Sha,
            findings = new[] { "Check the exact reviewed commit." } }) };
        Assert.Equal(Sha, Assert.Single(AssignedDevelopmentService.ReadReviewFeedback(Assignment(outcome))).SourceCommitSha);
    }

    [Theory]
    [InlineData("candidateCommitSha")]
    [InlineData("sourceCommitSha")]
    [InlineData("empty-canonical")]
    [InlineData("malformed-canonical")]
    [InlineData("missing-evidence")]
    [InlineData("wrong-evidence")]
    [InlineData("empty-findings")]
    public void Canonical_qa_still_rejects_conflicting_or_incomplete_evidence(string fault)
    {
        var payload = new Dictionary<string, object>
        { ["candidateDigest"] = Sha, ["findings"] = new[] { "Keep the exact-commit evidence." } };
        if (fault is "candidateCommitSha" or "sourceCommitSha") payload[fault] = new string('b', 40);
        if (fault == "empty-canonical") { payload["candidateDigest"] = ""; payload["sourceCommitSha"] = Sha; }
        if (fault == "malformed-canonical") payload["candidateDigest"] = new string('z', 40);
        if (fault == "empty-findings") payload["findings"] = Array.Empty<string>();
        var outcome = Outcome("failed") with { Output = JsonSerializer.SerializeToElement(payload) };
        if (fault == "missing-evidence") outcome = outcome with { Evidence = [] };
        if (fault == "wrong-evidence") outcome = outcome with { Evidence = [new("commit", "Wrong", new string('b', 40))] };
        Assert.Throws<OperationalDevelopmentException>(() => AssignedDevelopmentService.ReadReviewFeedback(Assignment(outcome)));
    }

    [Fact]
    public void Unfinished_and_nonreview_outcomes_do_not_become_findings()
    {
        Assert.Empty(AssignedDevelopmentService.ReadReviewFeedback(Assignment(
            Outcome() with { Disposition = WorkExecutionDispositions.Blocked }, Outcome("code-published"), Outcome("approved"))));
    }

    [Fact]
    public void Missing_or_mismatched_evidence_and_unbounded_feedback_block()
    {
        Assert.Throws<OperationalDevelopmentException>(() => AssignedDevelopmentService.ReadReviewFeedback(Assignment(Outcome() with { Evidence = [] })));
        Assert.Throws<OperationalDevelopmentException>(() => AssignedDevelopmentService.ReadReviewFeedback(Assignment(Outcome() with
        { Evidence = [new("commit", "Wrong source", new string('b', 40))] })));
        Assert.Throws<OperationalDevelopmentException>(() => AssignedDevelopmentService.ReadReviewFeedback(Assignment(Outcome() with
        { Output = JsonSerializer.SerializeToElement(new { candidateCommitSha = Sha, findings = Array.Empty<string>() }) })));
        Assert.Throws<OperationalDevelopmentException>(() => AssignedDevelopmentService.ReadReviewFeedback(Assignment(Enumerable.Range(0,17).Select(_ => Outcome()).ToArray())));
    }
}
