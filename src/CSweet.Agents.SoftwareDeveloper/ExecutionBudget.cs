using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Tools.Shell;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed record ExecutionBudget
{
    public Guid Attempt { get; init; }
    public int Turns { get; init; }
    public int TotalTurns { get; init; }
    public int ToolCalls { get; init; }
    public int PeakToolIteration { get; init; }
    public int MeteredTurns { get; init; }
    public long ReportedInputTokens { get; init; }
    public long ReportedOutputTokens { get; init; }
    public int LastImprovementTurn { get; init; }
    public bool Extended { get; init; }
    public bool ActionCorrectionOffered { get; init; }
    public bool OutputRecoveryUsed { get; init; }
    public string? StoppedOutputCode { get; init; }
    public string? StoppedCheckpoint { get; init; }
    public string[] RecentEdits { get; init; } = [];
    public string? ObservationSource { get; init; }
    public string[] Observations { get; init; } = [];
    public Dictionary<string, int> FailureCounts { get; init; } = new(StringComparer.Ordinal);
    public int LatestFailureCount { get; init; }
    public string? LastVerified { get; init; }
    public bool LastFailureResolved { get; init; }
    public string? LastFailure { get; init; }
}

internal sealed partial class DevelopmentWorkflow
{
    internal const int BaseTurns = 6;
    internal const int MaximumTurns = BaseTurns + 2;
    internal ExecutionBudget Budget { get; private set; } = retained?.Budget ?? new();

    internal void BindAttempt(Guid attempt)
    {
        if (Budget.Attempt == attempt) return;
        // A new authorized attempt may repair a stopped assignment. Keep its evidence and lifetime spend.
        Budget = Budget with { Attempt = attempt, Turns = 0, LastImprovementTurn = 0, Extended = false, ActionCorrectionOffered = false,
            OutputRecoveryUsed = false, StoppedOutputCode = null, StoppedCheckpoint = null };
    }

    internal string? SavedCheckpoint { get; set; }

    private bool CanExtend => !Budget.Extended && Budget.Turns == BaseTurns && Budget.LastImprovementTurn >= BaseTurns - 1;

    internal async Task ReserveOutputRecoveryAsync(string code, bool canContinue, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resume = canContinue && !Budget.OutputRecoveryUsed &&
            (Budget.Turns < BaseTurns || Budget.Extended && Budget.Turns < MaximumTurns || CanExtend);
        // Personal tasks have no assignment attempt ID. Keep their recovery spend but let
        // their own repair controller authorize subsequent work on the retained plan.
        var stopped = !resume && Budget.Attempt != Guid.Empty;
        Budget = Budget with { OutputRecoveryUsed = true, StoppedOutputCode = stopped ? code : null,
            StoppedCheckpoint = stopped ? SavedCheckpoint : null };
        await SaveAsync(token);
        if (!resume) throw new IncompleteGenerationException(code, SavedCheckpoint);
    }

    internal async Task<bool> TryOfferActionCorrectionAsync(CancellationToken token)
    {
        if (Budget.ActionCorrectionOffered) return false;
        Budget = Budget with { ActionCorrectionOffered = true };
        await SaveAsync(token);
        return true;
    }

    internal void ReconcileVerifiedChecks(CSweet.Agent.SDK.WorkspaceResumeSummary summary)
    {
        if (Budget.LastFailure is { } failure && summary.Validations.Any(check =>
            check.Succeeded && check.ExitCode == 0 && failure.StartsWith(check.Command + ": ", StringComparison.Ordinal)))
            Budget = Budget with { LastFailureResolved = true };
    }

    internal async Task BeginTurnAsync(CancellationToken token, bool reportCorrection = false)
    {
        token.ThrowIfCancellationRequested();
        if (Budget.StoppedOutputCode is { } code)
            throw new IncompleteGenerationException(code, Budget.StoppedCheckpoint);
        // A report submitted on the last work turn still gets its single metered correction.
        if (!reportCorrection && Budget.Turns >= BaseTurns)
        {
            if (CanExtend)
                Budget = Budget with { Extended = true };
            if (!Budget.Extended || Budget.Turns >= MaximumTurns)
                throw new DevelopmentBudgetException(Budget, Plan);
        }
        _toolIteration = 0;
        _turnStart = CurrentProgress();
        Budget = Budget with { Turns = Budget.Turns + 1, TotalTurns = Budget.TotalTurns + 1 };
        await SaveAsync(token);
    }

    internal async Task FinishTurnAsync(AgentResponse response, CancellationToken token)
    {
        Budget = Budget with { MeteredTurns = Budget.MeteredTurns + (response.Usage is null ? 0 : 1),
            ReportedInputTokens = Budget.ReportedInputTokens + (response.Usage?.InputTokenCount ?? 0),
            ReportedOutputTokens = Budget.ReportedOutputTokens + (response.Usage?.OutputTokenCount ?? 0) };
        await SaveAsync(token);
    }

    private static string CheckDiagnostic(ShellResult result)
    {
        var lines = (result.Stderr + "\n" + result.Stdout).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var detail = lines.FirstOrDefault(line => line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("failed", StringComparison.OrdinalIgnoreCase)) ?? lines.LastOrDefault();
        // Named failures are written to stdout by assertion reporters. The aggregate is often on stderr.
        var labels = lines.Where(line => line.StartsWith("FAIL ", StringComparison.Ordinal))
            .Select(line => line[5..].Trim().Split(" -> ", 2, StringSplitOptions.None)[0])
            .Where(label => label.Length > 0 && !label.Any(char.IsControl))
            .Select(label => label[..Math.Min(180, label.Length)]).Distinct(StringComparer.Ordinal).Take(4).ToArray();
        if (labels.Length > 0) return $"exit {result.ExitCode}, failed assertions: {string.Join(" | ", labels)}";
        return detail is null ? $"exit {result.ExitCode}" : $"exit {result.ExitCode}, {detail[..Math.Min(240, detail.Length)]}";
    }

    internal void ObserveCheck(string name, bool passed, string detail)
    {
        var identity = (passed ? "passed:" : "failed:") + name;
        // Count a verifier once per outcome on this source. Browser assertions are aggregated
        // by suite before this point, so older scenarios cannot exhaust the progress signal.
        var source = WorkspaceValidation.SourceFingerprint(root);
        string[] observations = source == Budget.ObservationSource ? Budget.Observations : [];
        var fresh = !observations.Contains(identity, StringComparer.Ordinal);
        var failures = Budget.FailureCounts;
        var count = failures.GetValueOrDefault(name);
        if (!passed && (count > 0 || failures.Count < 256))
            failures = new Dictionary<string, int>(failures, StringComparer.Ordinal) { [name] = ++count };
        Budget = Budget with {
            FailureCounts = failures, LatestFailureCount = passed ? Budget.LatestFailureCount : count,
            ObservationSource = source,
            Observations = fresh ? [.. observations, identity] : observations,
            LastImprovementTurn = fresh ? Budget.Turns : Budget.LastImprovementTurn,
            LastVerified = passed ? name : Budget.LastVerified,
            LastFailureResolved = passed && (Budget.LastFailureResolved ||
                Budget.LastFailure?.StartsWith(name + ": ", StringComparison.Ordinal) == true),
            LastFailure = passed ? Budget.LastFailure : $"{name}: {detail}"
        };
    }
}

internal sealed class DevelopmentBudgetException(ExecutionBudget budget, ExecutionPlan? plan) : Exception(
    $"Development turn budget reached ({budget.Turns} turns this attempt, {SoftwareDeveloperHarness.MaximumIterationsPerRequest} tool iterations allowed per request, peak observed tool iteration {budget.PeakToolIteration}). " +
    (budget.Extended ? "The progress-based extension was used. " : "No new focused verification in the final two turns. ") +
    $"Cumulative use: {budget.TotalTurns} turns, {budget.ToolCalls} tools, {budget.ReportedInputTokens} reported input and {budget.ReportedOutputTokens} output tokens (provider usage available for {budget.MeteredTurns} turns). " +
    $"Last verified: {budget.LastVerified ?? "none"}. Latest observed failure: {budget.LastFailure ?? "none"} (failed {budget.LatestFailureCount} times{(budget.LastFailureResolved ? ", subsequently passed" : "")}). " +
    $"Remaining planned step: {plan?.Steps[plan.CurrentStep].Requirement ?? "record and verify the accepted deliverable"}. " +
    "Producer: review the retained checkpoint and replan the remaining work.")
{
    internal ExecutionBudget Budget => budget;
}
