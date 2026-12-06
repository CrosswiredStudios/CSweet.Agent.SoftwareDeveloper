using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Fold ordered, exact-commit technical verdicts into the findings still owed on this ticket.</summary>
internal sealed class ReviewFindingLedger
{
    private readonly Dictionary<(string Target, string Id), (ReviewFeedback Review, int Index)> _open = [];

    internal void Apply(WorkExecutionOutcomeV1 outcome, ReviewFeedback? review)
    {
        var output = outcome.Output;
        if (output.ValueKind != JsonValueKind.Object || !output.TryGetProperty("openFindingIds", out _)) return;
        LedgerReceipt? receipt;
        try { receipt = output.Deserialize<LedgerReceipt>(JsonSerializerOptions.Web); }
        catch (JsonException) { return; }
        if (receipt is not { OpenFindingIds: { } open, Resolutions: { } resolutions, TargetCommitSha: { } target,
                SourceCommitSha: { } source } || !IsCommit(target) || !IsCommit(source) ||
            outcome.StageExecutionId == Guid.Empty || outcome.AttemptId == Guid.Empty || receipt.ReviewPerformed == false ||
            receipt.Approved != (outcome.OutcomeCode == "approved") ||
            !(outcome.Evidence ?? []).Where(e => e.Kind == "commit").Select(e => e.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase).SequenceEqual([source], StringComparer.OrdinalIgnoreCase)) return;

        var ids = open.ToHashSet(StringComparer.Ordinal);
        if (open.Any(string.IsNullOrWhiteSpace) || ids.Count != open.Length ||
            resolutions.Any(r => r is null || string.IsNullOrWhiteSpace(r.FindingId) ||
                r.Disposition is not ("resolved" or "unresolved") || ids.Contains(r.FindingId) != (r.Disposition == "unresolved")) ||
            resolutions.Select(r => r.FindingId).Distinct(StringComparer.Ordinal).Count() != resolutions.Length ||
            receipt.Approved == true && ids.Count != 0) return;

        target = target.ToLowerInvariant();
        foreach (var resolution in resolutions.Where(r => r.Disposition == "resolved"))
            Supersede((target, resolution.FindingId));

        // A legacy or criterion-only finding has no unambiguous positional ID. Keep its proof obligation.
        if (review is null || receipt.Findings is null || open.Length != receipt.Findings.Length ||
            !receipt.Findings.SequenceEqual(review.Findings, StringComparer.Ordinal)) return;
        for (var index = 0; index < open.Length; index++)
        {
            var key = (target, open[index]);
            Supersede(key);
            _open[key] = (review, index);
        }
    }

    private void Supersede((string Target, string Id) key)
    {
        if (_open.Remove(key, out var prior)) prior.Review.Superseded.Add(prior.Index);
    }

    private static bool IsCommit(string value) => value.Length is 40 or 64 && value.All(Uri.IsHexDigit);
    private sealed record LedgerReceipt(string? TargetCommitSha, string? SourceCommitSha, bool? Approved,
        bool? ReviewPerformed, string[]? Findings, string[]? OpenFindingIds, Resolution[]? Resolutions);
    private sealed record Resolution(string FindingId, string Disposition);
}
