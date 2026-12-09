using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed record WorkspaceTimeoutRepair(string Command, string Checkpoint, string Source)
{
    internal static WorkspaceTimeoutRepair? From(IReadOnlyList<WorkExecutionEvidence>? evidence, GitWorkspaceResult workspace, string root)
    {
        var item = evidence?.LastOrDefault(e => e.Kind == "workspace-command-timeout");
        if (item?.Name is not { } command || !WorkspaceProgress.SafeScriptCommand(command)) return null;
        TimeoutSource? data;
        try { data = JsonSerializer.Deserialize<TimeoutSource>(item.Value, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
        if (data is null || data.WorkspaceId != workspace.WorkspaceId || data.Checkpoint is not { Length: 40 or 64 } digest ||
            !digest.All(Uri.IsHexDigit)) return null;
        var source = WorkspaceValidation.SourceFingerprint(root);
        if (data.SourceFingerprint is { Length: > 0 } expected && !source.Equals(expected, StringComparison.OrdinalIgnoreCase)) return null;
        return new(command, digest, source);
    }

    private sealed record TimeoutSource(Guid WorkspaceId, string Checkpoint, string? SourceFingerprint);
    internal string Guidance => $"The previous execution timed out running `{Command}` on checkpoint {Checkpoint}. " +
        "Inspect the command and retained ticket discussion before replay. Isolate the failing step with a bounded diagnostic. " +
        "Repair the cause, checkpoint changes, then run the full verifier. If a measured environment change fixed the cause without a source edit, use recheck_after_timeout.";
    internal bool IsVerifier => Command.Split(' ') is [_, "run", var script] &&
        script.Split(':')[0] is "verify" or "test" or "check" or "typecheck" or "lint" or "build";
}
