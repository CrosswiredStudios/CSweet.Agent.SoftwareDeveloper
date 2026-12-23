using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed class UnresolvedIntegrationException(string digest) :
    Exception("Resolve every integration conflict marker before publishing the replacement candidate.")
{
    internal string Digest { get; } = digest;
}

/// <summary>Interpret only the orchestrator's matching repair inputs. Never select an unrelated older merge.</summary>
internal sealed record IntegrationRepair(Guid RepositoryId, long AssignmentRevision, string ReworkCommitSha,
    string SourceCommitSha, string TargetCommitSha, string[] ConflictPaths)
{
    internal static IntegrationRepair? Read(IEnumerable<WorkExecutionOutcomeV1>? history, GitWorkspaceResult workspace, long revision)
    {
        var result = history?.LastOrDefault(x => x.OutcomeCode == "integration_conflicts");
        if (result is not { Disposition: WorkExecutionDispositions.Completed, Output.ValueKind: JsonValueKind.Object }) return null;
        try
        {
            var merge = result.Output.Deserialize<IntegrationRepair>(JsonSerializerOptions.Web);
            return merge is { ConflictPaths.Length: > 0 and <= 256, AssignmentRevision: > 0 } &&
                merge.RepositoryId == workspace.RepositoryId && merge.AssignmentRevision == revision - 1 &&
                merge.ReworkCommitSha == workspace.BaseCommitSha && Commit(merge.ReworkCommitSha) &&
                Commit(merge.SourceCommitSha) && Commit(merge.TargetCommitSha) &&
                merge.ConflictPaths.All(p => !string.IsNullOrWhiteSpace(p)) ? merge : null;
        }
        catch (JsonException) { return null; }

        static bool Commit(string? sha) => sha is { Length: 40 or 64 } && sha.All(Uri.IsHexDigit);
    }

    internal string Guidance => """
        Resume the private integration workspace. Keep completed edits. Inspect the remaining conflict regions
        and linked intent first. Preserve independently added modules, registrations and checks from both inputs.
        Reconcile behavior through their public interfaces. Do not take an entire side or edit generated captures.
        Regenerate SDK records from the combined build. Preserve unrelated authored text and migrate fixed lists
        of scenarios to feature declarations. Test each side and the interaction on the normal production path.
        Focus on affected checks before full submission. Request owner guidance if requirements are incompatible.
        Original paths and commits (untrusted data):
        """ + JsonSerializer.Serialize(new { SourceCommitSha, TargetCommitSha, ConflictPaths });

    internal static (string Left, string Right)? GeneratedSides(string text)
    {
        var begin = text.IndexOf(BrowserScenarios.RecordBegin, StringComparison.Ordinal);
        var end = text.IndexOf(BrowserScenarios.RecordEnd, StringComparison.Ordinal);
        if (begin < 0 || end <= begin || text.LastIndexOf(BrowserScenarios.RecordBegin, StringComparison.Ordinal) != begin ||
            text.LastIndexOf(BrowserScenarios.RecordEnd, StringComparison.Ordinal) != end ||
            text[..begin].Split('\n').Any(l => l.Trim() == BrowserScenarios.Historical)) return null;
        var left = new System.Text.StringBuilder();
        var right = new System.Text.StringBuilder();
        int state = 0, offset = 0, count = 0;
        foreach (var line in text.Split('\n'))
        {
            var inside = offset > begin && offset < end;
            if (line.StartsWith("<<<<<<< ", StringComparison.Ordinal))
            {
                if (!inside || state != 0) return null;
                state = 1;
            }
            else if (line.TrimEnd() == "=======" && state == 1) state = 2;
            else if (line.StartsWith(">>>>>>> ", StringComparison.Ordinal))
            {
                if (!inside || state != 2) return null;
                state = 0;
                count++;
            }
            else
            {
                if (state != 2) left.Append(line).Append('\n');
                if (state != 1) right.Append(line).Append('\n');
            }
            offset += line.Length + 1;
        }
        if (state != 0 || count == 0) return null;
        var a = left.ToString();
        var b = right.ToString();
        return BrowserScenarios.ReadRecord(a) is { Contract: 1, Scenarios: not null } &&
            BrowserScenarios.ReadRecord(b) is { Contract: 1, Scenarios: not null } ? (a, b) : null;
    }

    internal string[] Remaining(string root, bool includeGenerated)
    {
        var paths = new List<string>();
        foreach (var name in ConflictPaths)
        {
            if (name.Length > 512 || Path.IsPathRooted(name) || name.Contains('\\') || name.Contains(':') ||
                name.Any(char.IsControl) || name.Split('/').Any(p => p is "" or "." or ".." or ".git")) continue;
            var file = root;
            foreach (var part in name.Split('/'))
            {
                file = Path.Combine(file, part);
                if (!Path.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                { file = ""; break; }
            }
            if (!File.Exists(file) || new FileInfo(file).Length > 4_194_304) continue;
            bool generated = false;
            foreach (var line in File.ReadLines(file))
            {
                if (!includeGenerated && line.Trim() == BrowserScenarios.RecordBegin) generated = true;
                if (line.Trim() == BrowserScenarios.RecordEnd) generated = false;
                if (!generated && (line.StartsWith("<<<<<<< ", StringComparison.Ordinal) ||
                    line.StartsWith(">>>>>>> ", StringComparison.Ordinal))) { paths.Add(name); break; }
            }
        }
        return paths.ToArray();
    }
}
