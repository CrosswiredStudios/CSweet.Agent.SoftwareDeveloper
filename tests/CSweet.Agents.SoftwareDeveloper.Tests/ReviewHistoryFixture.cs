using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

internal static class ReviewHistoryFixture
{
    // The three recorded #16 decisions had 7, 5 and 2 open findings. Each re-review explicitly
    // resolved the previous round. Substitute generic input and keep the sender's receipt shape.
    internal static WorkExecutionOutcomeV1[] ThreeRounds()
    {
        string[] previous = [];
        return new[] { 7, 5, 2 }.Select((count, round) =>
        {
            var open = Enumerable.Range(1, count).Select(n => $"round{round + 1}-finding{n}").ToArray();
            var receipt = Verdict((char)('a' + round), open, previous);
            previous = open;
            return receipt;
        }).ToArray();
    }

    internal static WorkExecutionOutcomeV1 Verdict(char source, string[] open, string[] closed, char target = 'f')
    {
        var commit = new string(source, 40);
        var approved = open.Length == 0;
        return new(Guid.NewGuid(), Guid.NewGuid(), WorkExecutionDispositions.Completed, approved ? "approved" : "rejected",
            "Independent review of the candidate", JsonSerializer.SerializeToElement(new
            {
                sourceCommitSha = commit, targetCommitSha = new string(target, 40), approved,
                findings = open.Select(id => "Verify " + id).ToArray(), openFindingIds = open,
                resolutions = open.Select(id => new { findingId = id, disposition = "unresolved" })
                    .Concat(closed.Select(id => new { findingId = id, disposition = "resolved" })).ToArray()
            }), [new("commit", "Reviewed candidate", commit)], []);
    }
}
