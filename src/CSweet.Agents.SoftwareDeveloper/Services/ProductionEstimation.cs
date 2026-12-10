using System.Security.Cryptography;
using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agents.SoftwareDeveloper;

// Compatibility with the Producer's existing production-planning wire protocol.
// These are proposals only; readiness, assignment and sprint activation remain platform-owned.
internal static class ProductionEstimation
{
    private const string RequestType = "video-game.production.role-estimate-request.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<AgentCoordinationTurnResult?> TryHandleAsync(AgentCoordinationTurnRequest request,
        AgentRuntimeContext context, Func<CancellationToken,Task<Microsoft.Extensions.AI.IChatClient>> createClient, CancellationToken ct)
    {
        var turn = request.Transcript.OrderByDescending(x => x.Ordinal)
            .FirstOrDefault(x => x.Artifact?.Type == RequestType);
        if (turn?.Artifact is not { } artifact) return null;
        if (request.SourceKind != "Board" || request.WorkContext?.WorkstreamId is null ||
            request.WorkContext.BoardId is not { } boardId ||
            turn.SpeakerOrganizationUserId != request.Counterpart.OrganizationUserId ||
            artifact.SchemaVersion != "1.0" || !artifact.IsFinalPage)
            return AgentCoordinationTurnResult.Blocked("Estimation requires a current counterpart-authored board request within a project.");
        ProductionEstimateRequest? scope;
        try { scope = artifact.Payload.Deserialize<ProductionEstimateRequest>(JsonOptions); }
        catch (JsonException) { return AgentCoordinationTurnResult.Blocked("The typed estimate request is malformed."); }
        if (scope is null || scope.BoardId != boardId || scope.PlanningRevision <= 0 ||
            string.IsNullOrWhiteSpace(scope.PlanningDigest) || string.IsNullOrWhiteSpace(scope.RequestFingerprint) ||
            scope.RequestFingerprint != artifact.Key || scope.RoleKey is not ("game-engineer" or "software-developer") ||
            scope.WorkItems is not { Count: > 0 and <= 200 } ||
            scope.WorkItems.Any(x => x is null || x.WorkItemId == Guid.Empty || x.AccountableRoleKey != scope.RoleKey ||
                string.IsNullOrWhiteSpace(x.Title) || !HasText(x.Requirements) || !HasText(x.AcceptanceCriteria) ||
                x.Constraints is null || x.DependencyWorkItemIds is null ||
                string.IsNullOrWhiteSpace(x.ArtifactPackageDigest) || string.IsNullOrWhiteSpace(x.AssignmentDecisionFingerprint)) ||
            scope.WorkItems.Select(x => x.WorkItemId).Distinct().Count() != scope.WorkItems.Count)
            return AgentCoordinationTurnResult.Blocked("The estimate request is stale, incomplete, or outside the developer's accountable role.");

        // Use the same initial sizing policy as the production specialist kit, with
        // explicit assumptions. A proposal is not an execution or calendar commitment.
        using var client=await createClient(ct);
        if (!artifact.Payload.TryGetProperty("effortBasis", out var basis) || basis.ValueKind != JsonValueKind.String ||
            basis.GetString() is not { Length: 64 } binding || !binding.All(Uri.IsHexDigit))
            return await WorkPlanningJudgments.EstimateAsync(artifact.Payload,scope.RequestFingerprint,context,client,null,ct);

        // Bind reuse to the same author and actual inputs. An older Producer without an explicit
        // staffing basis uses the original envelope-specific assessment path.
        var work = artifact.Payload.GetProperty("WorkItems").EnumerateArray().Select(item =>
            item.EnumerateObject().Where(p => p.Name is not ("EstimatePoints" or "EstimateSourceDigest" or "AssignmentDecisionFingerprint"))
                .OrderBy(p => p.Name, StringComparer.Ordinal).ToDictionary(p => p.Name, p => p.Value)).ToArray();
        var key = AgentOperatingStateKey.Create("developer-effort:v1", new {
            request.WorkContext.WorkstreamId, request.Counterpart.OrganizationUserId, context.InstallationId,
            scope.BoardId, scope.RoleKey, binding, scope.PlanningDigest, work,
            direction = artifact.Payload.TryGetProperty("capacityDirection", out var direction) ? (JsonElement?)direction : null });
        var retained = await DurableWorkHandoff.GetOrCreateAsync(key, "developer.effort.v1", async () => {
            var initial = await WorkPlanningJudgments.EstimateAsync(artifact.Payload,scope.RequestFingerprint,context,client,null,ct);
            return new RetainedEffort(artifact.Digest, initial.Artifact ?? throw new InvalidOperationException(initial.Content));
        }, context, ct);
        var prior = retained.Proposal;
        if (prior.Key == artifact.Key && (retained.InputDigest != artifact.Digest ||
            prior.Payload.GetProperty("PlanningRevision").GetInt64() != scope.PlanningRevision))
            return AgentCoordinationTurnResult.Blocked("The estimate request key already belongs to a different revision.");
        if (prior.Key == artifact.Key)
            return AgentCoordinationTurnResult.Completed("Estimated the assigned scope. Staffing and preflight are still required.", prior);

        var revisionKey = AgentOperatingStateKey.Create("developer-effort-review:v1", new { effortKey = key, artifact.Key, artifact.Digest });
        var revised = await DurableWorkHandoff.GetOrCreateAsync(revisionKey, "developer.effort-review.v1", async () => {
            var notes = await AgentModelJson.ReadAsync(client, [
                new(Microsoft.Extensions.AI.ChatRole.System, "Review technical prerequisites for these previously estimated tickets. Effort and staffing inputs are unchanged. Return only {assumptions:[],blockers:[]} with concise current conditions. Do not infer that a dependency was met from a planning revision."),
                new(Microsoft.Extensions.AI.ChatRole.User, JsonSerializer.Serialize(new { work,
                    priorAssumptions = prior.Payload.GetProperty("Assumptions"), priorBlockers = prior.Payload.GetProperty("Blockers") }, JsonOptions))
            ], new AgentModelJsonRequest<ReviewNotes>("estimate prerequisites") { CorrectionLimit = 1,
                Normalize = n => n.Assumptions is not null && n.Blockers is not null ? n :
                    throw new AgentModelJsonException("Supply both assumptions and blockers arrays.") }, ct);
            var payload = System.Text.Json.Nodes.JsonNode.Parse(prior.Payload.GetRawText())!.AsObject();
            payload["PlanningRevision"] = scope.PlanningRevision;
            payload["AssessmentStateKey"] = revisionKey;
            payload["Assumptions"] = JsonSerializer.SerializeToNode(notes.Assumptions);
            payload["Blockers"] = JsonSerializer.SerializeToNode(notes.Blockers);
            payload.Remove("ProposalDigest");
            payload["ProposalDigest"] = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { artifact.Key, payload })));
            return prior with { Key = artifact.Key, Payload = JsonSerializer.SerializeToElement(payload) };
        }, context, ct);
        return AgentCoordinationTurnResult.Completed("Confirmed the existing effort and reviewed prerequisites for the current revision.", revised);
    }

    private sealed record RetainedEffort(string InputDigest, AgentCoordinationArtifactSubmission Proposal);
    private sealed record ReviewNotes(string[] Assumptions, string[] Blockers);

    private static bool HasText(IReadOnlyList<string>? values) =>
        values is { Count: > 0 } && values.All(x => !string.IsNullOrWhiteSpace(x));
}

internal sealed record ProductionEstimateRequest(Guid BoardId, string RoleKey, long PlanningRevision,
    string PlanningDigest, IReadOnlyList<ProductionSprintCandidate> WorkItems, string RequestFingerprint);
internal sealed record ProductionSprintCandidate(Guid WorkItemId, string Title, string AccountableRoleKey,
    IReadOnlyList<string> Requirements, IReadOnlyList<string> AcceptanceCriteria, IReadOnlyList<string> Constraints,
    IReadOnlyList<Guid> DependencyWorkItemIds, string ArtifactPackageDigest, string AssignmentDecisionFingerprint);
internal sealed record ProductionItemEstimate(Guid WorkItemId, decimal EstimatePoints, string Confidence);
internal sealed record ProductionEstimateProposal(Guid BoardId, string RoleKey, long PlanningRevision,
    string PlanningDigest, IReadOnlyList<ProductionItemEstimate> Estimates, decimal AvailableSprintCapacity,
    IReadOnlyList<string> Assumptions, IReadOnlyList<string> Blockers, string ProposalDigest);
