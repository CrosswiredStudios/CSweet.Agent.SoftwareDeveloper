using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

// A retained candidate is available even when a final check invalidated its own receipt.
internal sealed class EvidenceMutationException(string command, string checkpoint, string fingerprint)
    : Exception(Guidance)
{
    internal const string Guidance = "This check rewrote source or evidence during final verification. " +
        "Separate preparation from verification. Replace the writer in validations with a read-only assertion " +
        "covering the same requirement or compare a fresh capture in temporary storage. Preserve all required checks.";

    internal const string Direction = "Repair final verification from checkpoint ";

    internal static void CheckRestoredSource(string? direction, string root)
    {
        if (direction?.StartsWith(Direction, StringComparison.Ordinal) != true) return;
        var header = direction[Direction.Length..].Split('\n', 2)[0];
        if (header == "retained by this assignment") return; // Older results carried no digest.
        if (header.Split(' ') is not [_, "source", var expected] || expected != WorkspaceValidation.SourceFingerprint(root))
            throw new OperationalDevelopmentException("The restored source differs from the retained verification checkpoint. Reconcile the workspace before proceeding.");
    }

    internal WorkExecutionOutcomeV1 Block(WorkExecutionAssignment assignment, bool repeated)
    {
        var summary = "Final verification changed the candidate. The author must separate generation and read-only checks. " +
            "The work is saved for repair. " + DevelopmentDiagnostics.SanitizeBlocker(command);
        return new(assignment.StageExecutionId, assignment.AttemptId, WorkExecutionDispositions.Blocked, "blocked", summary,
            JsonSerializer.SerializeToElement(new { checkpoint, sourceFingerprint = fingerprint, assignment.AssignmentRevision },
                JsonSerializerOptions.Web), [new("checkpoint", "Retained developer workspace", checkpoint)],
            [repeated ? "development.verification_mutation.exhausted" : "development.verification_mutation"]);
    }
}
