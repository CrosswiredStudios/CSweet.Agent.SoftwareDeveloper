namespace CSweet.Agents.SoftwareDeveloper;

internal static class ReviewRegression
{
    internal static async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome candidate,
        IReadOnlyList<ReviewFeedback> reviews, string root, WorkspaceValidation history, BoundedWorkspaceShell shell,
        CancellationToken token)
    {
        var resolutions = candidate.FindingResolutions ?? [];
        var checks = candidate.Validations.ToList();
        var source = WorkspaceValidation.SourceFingerprint(root);
        var controls = new Dictionary<string, (int Code, string Output)>(StringComparer.Ordinal);
        foreach (var (review, i) in reviews.Select((review, i) => (review, i)))
        {
            if (!review.ReviewPerformed) continue;
            for (var j = 0; j < review.Findings.Count; j++)
            {
                var id = $"R{i + 1}.{j + 1}";
                var matches = resolutions.Where(r => r.FindingId == id).ToArray();
                if (matches.Length != 1) return Fail(id, "Address this finding exactly once and name its focused regression command.");
                var answer = matches[0];
                if (answer.Resolution == FindingResolutionKinds.NeedsDecision)
                    throw new DecisionRequiredException(DecisionRequired.Bound(id + " requires a decision. " + answer.Evidence));
                var command = answer.RegressionCommand?.Trim();
                var index = checks.FindIndex(c => c.Command == command && c.Succeeded && c.ExitCode == 0);
                if (index < 0 || command is null || !WorkspaceValidation.IsStandalone(command))
                    return Fail(id, "Run and include regressionCommand in validations for the exact behavior under review.");
                if (answer.Resolution != FindingResolutionKinds.Fixed) continue;
                var message = answer.FailureDiagnostic?.Trim();
                if (message is not { Length: >= 4 and <= 512 })
                    return Fail(id, "Supply failureDiagnostic from the failing behavioral assertion.");
                if (!history.ObservedFailure(command, source, message))
                {
                    var control = answer.NegativeControlCommand?.Trim();
                    if (control is null || !control.StartsWith(command + " ", StringComparison.Ordinal) || !WorkspaceValidation.IsStandalone(control))
                        return Fail(id, "The focused assertion has no observed failure. Run it against the reported defect or provide the same test command with negative-control arguments.");
                    if (!controls.TryGetValue(control, out var result))
                    {
                        var run = await shell.RunAsync(control, token);
                        if (run.TimedOut || WorkspaceValidation.SourceFingerprint(root) != source)
                            return Fail(id, "The negative control timed out or modified the submitted files. Use an isolated fixture.");
                        result = (run.ExitCode, run.Stderr + "\n" + run.Stdout);
                        controls.Add(control, result);
                    }
                    if (result.Code is <= 0 or >= 126 || !result.Output.Contains(message, StringComparison.Ordinal))
                        return Fail(id, "The negative control must fail with the named behavioral assertion. A green control or an unrelated exit is insufficient.");
                }
                var check = checks[index];
                checks[index] = check with { DiagnosticExcerpt = (check.DiagnosticExcerpt + $"\n{id}: observed failing assertion '{message}' and passing {command}.").Trim() };
            }
        }
        return candidate with { Validations = checks };

        SoftwareDevelopmentOutcome Fail(string id, string reason) => candidate with
        {
            Validations = [.. checks, new("regression " + id, false, -1, reason)]
        };
    }
}
