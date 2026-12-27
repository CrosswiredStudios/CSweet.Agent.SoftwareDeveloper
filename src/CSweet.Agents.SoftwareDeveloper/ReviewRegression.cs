namespace CSweet.Agents.SoftwareDeveloper;

internal sealed record ReviewCommandPair(string FindingId, string RegressionCommand, string? NegativeControlCommand);
internal sealed class ReviewProofException(string checkpoint, string source, List<ReviewCommandPair> pairs)
    : Exception(ReviewRegression.PairSummary(pairs))
{
    internal string Checkpoint { get; } = checkpoint;
    internal string SourceFingerprint { get; } = source;
    internal List<ReviewCommandPair> Pairs { get; } = pairs;
}

internal static class ReviewRegression
{
    internal const string PairDiagnostic = "development.review_proof.command_pair";
    internal const string Exhausted = PairDiagnostic + ".exhausted";
    internal const string PairRule = "Supply fixtureArguments for the same regressionCommand. Remove the separate negativeControlCommand. The broken example must fail the named assertion.";
    internal static string PairSummary(List<ReviewCommandPair> pairs) => PairRule + "\n" +
        string.Join("\n", pairs.Select(p => $"{p.FindingId}: passing [{p.RegressionCommand}], control [{p.NegativeControlCommand ?? "(missing)"}]"));

    // Keep the shape of the proof independent of the shell and the cost of a submission.
    // A preflight can reject a report, but cannot issue a passing receipt.
    internal static SoftwareDevelopmentOutcome? Preflight(SoftwareDevelopmentOutcome candidate,
        IReadOnlyList<ReviewFeedback> reviews, WorkspaceValidation history, string source)
    {
        var errors = new List<SoftwareDevelopmentValidation>();
        var pairs = new List<ReviewCommandPair>();
        var resolutions = candidate.FindingResolutions ?? [];
        foreach (var (review, i) in reviews.Select((review, i) => (review, i)))
        {
            if (!review.ReviewPerformed) continue;
            foreach (var finding in review.ActiveFindings(i))
            {
                var id = finding.Id;
                void Fail(string reason) => errors.Add(new("regression " + id, false, -1, reason));
                var matches = resolutions.Where(r => r.FindingId == id).ToArray();
                if (matches.Length != 1)
                {
                    Fail("Address this finding exactly once and name its focused regression command.");
                    continue;
                }
                var answer = matches[0];
                if (answer.Resolution == FindingResolutionKinds.NeedsDecision)
                    throw new DecisionRequiredException(DecisionRequired.Bound(id + " requires a decision. " + answer.Evidence));
                var command = answer.RegressionCommand?.Trim();
                if (command is null || !WorkspaceValidation.IsStandalone(command) ||
                    !candidate.Validations.Any(v => v.Command.Trim() == command))
                {
                    Fail("Run and include regressionCommand in validations for the exact behavior under review.");
                    continue;
                }
                if (answer.Resolution != FindingResolutionKinds.Fixed) continue;
                var message = answer.FailureDiagnostic?.Trim();
                if (message is not { Length: >= 4 and <= 512 })
                {
                    Fail("Name the expected behavioral assertion in failureDiagnostic.");
                    continue;
                }
                if (history.ObservedFailure(command, source, message)) continue;
                var control = answer.NegativeControlCommand?.Trim();
                if (control is not null && !WorkspaceValidation.IsStandalone(control))
                    Fail("The negative control must be a standalone validation command.");
                else if (control is null || !control.StartsWith(command + " ", StringComparison.Ordinal))
                    pairs.Add(new(id, command, control));
            }
        }
        if (pairs.Count > 0) errors.Add(new("review proof format", false, -1, PairSummary(pairs)));
        if (errors.Count == 0) return null;
        return candidate with { Validations = errors, InvalidReviewPairs = errors.Count == 1 ? pairs : [] };
    }

    internal static async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome candidate,
        IReadOnlyList<ReviewFeedback> reviews, string root, WorkspaceValidation history, BoundedWorkspaceShell shell,
        CancellationToken token)
    {
        var source = WorkspaceValidation.SourceFingerprint(root);
        // The browser runner can refresh source records, so check history again on the final tree.
        if (Preflight(candidate, reviews, history, source) is { } failure)
            return failure with { Validations = [.. candidate.Validations, .. failure.Validations],
                InvalidReviewPairs = candidate.Validations.All(c => c.Succeeded && c.ExitCode == 0) ? failure.InvalidReviewPairs : [] };
        var checks = candidate.Validations.ToList();
        if (checks.Any(c => !c.Succeeded || c.ExitCode != 0)) return candidate;
        var controls = new Dictionary<string, (int Code, string Output)>(StringComparer.Ordinal);
        var unprovenFixes = new List<string>();
        foreach (var (review, i) in reviews.Select((review, i) => (review, i)))
        {
            if (!review.ReviewPerformed) continue;
            foreach (var finding in review.ActiveFindings(i))
            {
                var id = finding.Id;
                var answer = candidate.FindingResolutions!.Single(r => r.FindingId == id);
                if (answer.Resolution != FindingResolutionKinds.Fixed) continue;
                var command = answer.RegressionCommand!.Trim();
                var index = checks.FindIndex(c => c.Command.Trim() == command);
                var message = answer.FailureDiagnostic!.Trim();
                var proof = "Earlier run of the regression observed the failing assertion";
                if (!history.ObservedFailure(command, source, message))
                {
                    var control = answer.NegativeControlCommand!.Trim();
                    if (!controls.TryGetValue(control, out var result))
                    {
                        var run = await shell.RunAsync(control, token);
                        if (run.TimedOut || WorkspaceValidation.SourceFingerprint(root) != source)
                        {
                            AddFailure(id, "The negative control timed out or modified the submitted files. Use an isolated fixture.");
                            return candidate with { Validations = checks, UnprovenFixes = unprovenFixes };
                        }
                        result = (run.ExitCode, run.Stderr + "\n" + run.Stdout);
                        controls.Add(control, result);
                    }
                    if (result.Code is <= 0 or >= 126 || !result.Output.Contains(message, StringComparison.Ordinal))
                    {
                        var reason = result.Code switch {
                            0 => "The broken fixture passed.",
                            < 0 or >= 126 => "The control did not exit with a behavioral failure.",
                            _ => "The failure did not contain the submitted assertion."
                        };
                        var output = result.Output.Trim();
                        checks.Add(new(control, false, result.Code, $"{id}: {reason} Use a distinctive, stable literal from the intended assertion. " +
                            "Exclude per-run ports, paths, timestamps and IDs. If the wrong check fired, repair the fixture. " +
                            "Observed control output: " + (output.Length == 0 ? "(empty)" : output[..Math.Min(1500, output.Length)])));
                        unprovenFixes.Add(id);
                        continue;
                    }
                    proof = $"Negative control [{control}] exited {result.Code} with the assertion";
                }
                var check = checks[index];
                checks[index] = check with { DiagnosticExcerpt = (check.DiagnosticExcerpt + $"\n{id}: {proof} '{message}'. Passing regression [{command}] exited 0.").Trim() };
            }
        }
        return candidate with { Validations = checks, UnprovenFixes = unprovenFixes };

        void AddFailure(string id, string reason) => checks.Add(new("regression " + id, false, -1, reason));
    }
}
