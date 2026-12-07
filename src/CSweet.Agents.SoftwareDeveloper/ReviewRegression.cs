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
    internal const string PairRule = "Keep the entire passing regressionCommand and append a fixture argument. The control must fail with the named assertion.";
    internal static string PairSummary(List<ReviewCommandPair> pairs) => PairRule + "\n" +
        string.Join("\n", pairs.Select(p => $"{p.FindingId}: passing [{p.RegressionCommand}], control [{p.NegativeControlCommand ?? "(missing)"}]"));

    internal static async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome candidate,
        IReadOnlyList<ReviewFeedback> reviews, string root, WorkspaceValidation history, BoundedWorkspaceShell shell,
        CancellationToken token)
    {
        var invalidPairs = new List<ReviewCommandPair>();
        var resolutions = candidate.FindingResolutions ?? [];
        var checks = candidate.Validations.ToList();
        var source = WorkspaceValidation.SourceFingerprint(root);
        var controls = new Dictionary<string, (int Code, string Output)>(StringComparer.Ordinal);
        var unprovenFixes = new List<string>();
        foreach (var (review, i) in reviews.Select((review, i) => (review, i)))
        {
            if (!review.ReviewPerformed) continue;
            foreach (var finding in review.ActiveFindings(i))
            {
                var id = finding.Id;
                var matches = resolutions.Where(r => r.FindingId == id).ToArray();
                if (matches.Length != 1)
                {
                    AddFailure(id, "Address this finding exactly once and name its focused regression command.");
                    continue;
                }
                var answer = matches[0];
                if (answer.Resolution == FindingResolutionKinds.NeedsDecision)
                    throw new DecisionRequiredException(DecisionRequired.Bound(id + " requires a decision. " + answer.Evidence));
                var command = answer.RegressionCommand?.Trim();
                var index = checks.FindIndex(c => c.Command == command && c.Succeeded && c.ExitCode == 0);
                if (index < 0 || command is null || !WorkspaceValidation.IsStandalone(command))
                {
                    AddFailure(id, "Run and include regressionCommand in validations for the exact behavior under review.");
                    continue;
                }
                if (answer.Resolution != FindingResolutionKinds.Fixed) continue;
                var message = answer.FailureDiagnostic?.Trim();
                if (message is not { Length: >= 4 and <= 512 })
                {
                    AddFailure(id, "Supply failureDiagnostic from the failing behavioral assertion.");
                    continue;
                }
                var proof = "Earlier run of the regression observed the failing assertion";
                if (!history.ObservedFailure(command, source, message))
                {
                    var control = answer.NegativeControlCommand?.Trim();
                    if (control is not null && !WorkspaceValidation.IsStandalone(control))
                    {
                        AddFailure(id, "The negative control must be a standalone validation command.");
                        continue;
                    }
                    if (control is null || !control.StartsWith(command + " ", StringComparison.Ordinal))
                    {
                        invalidPairs.Add(new(id, command, control));
                        continue;
                    }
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
        if (invalidPairs.Count > 0)
        {
            var formatOnly = checks.All(c => c.Succeeded && c.ExitCode == 0);
            checks.Add(new("review proof format", false, -1, PairSummary(invalidPairs)));
            if (formatOnly) return candidate with { InvalidReviewPairs = invalidPairs, Validations = checks };
        }
        return candidate with { Validations = checks, UnprovenFixes = unprovenFixes };

        void AddFailure(string id, string reason) => checks.Add(new("regression " + id, false, -1, reason));
    }
}
