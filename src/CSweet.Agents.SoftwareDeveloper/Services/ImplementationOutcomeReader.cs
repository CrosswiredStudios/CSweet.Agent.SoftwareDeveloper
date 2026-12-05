using System.Text.Json;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed class ImplementationOutcomeException(string message, bool allowImplementationRepair = false) : InvalidOperationException(message)
{
    internal string CorrectionPrompt => allowImplementationRepair ? Message : Message + "\nCorrect .csweet/outcome.json with the workspace tools. Preserve the implementation and the commands actually run.";
}

internal static class ImplementationOutcomeReader
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    internal const int MaximumFindingIdLength = 128;
    internal const int MaximumEvidenceLength = 4000;

    internal static async Task<SoftwareDevelopmentOutcome> ReadAsync(
        string workspacePath,
        CancellationToken cancellationToken, bool hasRuntimeChecks = false)
    {
        var root = Path.GetFullPath(workspacePath);
        var path = Path.GetFullPath(Path.Combine(root, ".csweet", "outcome.json"));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, comparison) || !File.Exists(path))
            throw new ImplementationOutcomeException("The completion report .csweet/outcome.json is missing.");

        SoftwareDevelopmentOutcome? outcome;
        try
        {
            // File tools may write a UTF-8 BOM. Treat it as an encoding marker.
            var json = await File.ReadAllTextAsync(path, cancellationToken);
            outcome = JsonSerializer.Deserialize<SoftwareDevelopmentOutcome>(
                json, SerializerOptions);
        }
        catch (JsonException error)
        {
            if (error.Path is { } pathInReport && pathInReport.StartsWith("$.validations[", StringComparison.OrdinalIgnoreCase)
                && pathInReport.EndsWith(']'))
                throw new ImplementationOutcomeException(
                    $"The completion report field {pathInReport} must be an object with a command string. Use {{\"command\":\"...\"}} for each validation.");
            throw new ImplementationOutcomeException(
                $"The completion report requires valid JSON matching the report schema. {error.Message}");
        }

        if (outcome is null || string.IsNullOrWhiteSpace(outcome.Summary))
            throw new ImplementationOutcomeException("The completion report requires a nonempty summary of what was implemented or verified.");
        if (outcome.ChangedFiles is null || outcome.ChangedFiles.Any(string.IsNullOrWhiteSpace))
            throw new ImplementationOutcomeException("The completion report requires a changedFiles array of file paths; use [] when retained work already satisfies the task.");
        if (outcome.Validations is null || (!hasRuntimeChecks && outcome.Validations.Count == 0))
            throw new ImplementationOutcomeException("The completion report requires validations with the commands actually run and their real results, including for unchanged work.");
        for (var index = 0; index < outcome.Validations.Count; index++)
            if (string.IsNullOrWhiteSpace(outcome.Validations[index]?.Command))
                throw new ImplementationOutcomeException($"The completion report field $.validations[{index}].command requires a nonempty command string.");
        if (outcome.FindingResolutions is { } resolutions)
        {
            // Reject only what cannot be used. An ID is matched against the prompt's review IDs later, and an
            // entry that matches none is harmless, so the ID's form is not a reason to discard finished work:
            // a delivery finding named in a corrective ticket is a 36-character GUID. Bounds are applied by
            // trimming, not by refusing the report.
            if (resolutions.Count > 128 || resolutions.Any(x => x is null ||
                    string.IsNullOrWhiteSpace(x.FindingId) || x.FindingId.Trim().Length > MaximumFindingIdLength ||
                    !FindingResolutionKinds.IsKnown(x.Resolution) || string.IsNullOrWhiteSpace(x.Evidence)))
                throw new ImplementationOutcomeException(
                    "The completion report findingResolutions entries each require a findingId, a resolution of fixed, already-resolved, disputed or needs-decision, and evidence.");
            var green = outcome.Validations.Select(v => v.Command.Trim()).ToHashSet(StringComparer.Ordinal);
            var misplaced = resolutions.Where(r => r.Resolution == FindingResolutionKinds.Fixed &&
                r.NegativeControlCommand is { } control && green.Contains(control.Trim())).ToArray();
            if (misplaced.Length > 0)
                throw new ImplementationOutcomeException("Expected-failure controls go only in findingResolutions[].negativeControlCommand. " +
                    "Remove these controls from validations and retain their passing regression commands: " +
                    string.Join(", ", misplaced.Select(r => $"{r.FindingId} [{r.NegativeControlCommand}]")));
            outcome = outcome with
            {
                FindingResolutions = resolutions.Select(x => x with
                {
                    FindingId = x.FindingId.Trim(),
                    Evidence = x.Evidence.Length > MaximumEvidenceLength ? x.Evidence[..MaximumEvidenceLength] : x.Evidence
                }).ToArray()
            };
        }

        File.Delete(path);
        return outcome;
    }
}
