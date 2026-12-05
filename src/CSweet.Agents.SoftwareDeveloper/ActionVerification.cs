using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed class ActionVerification(string root, string adapterSource, string contractSource, string runner) : AIFunction
{
    private const string Adapter = "csweet-action-adapter.mjs";
    private const string Contract = "csweet-action-contract.json";
    private const string Runner = "verify-action-checks.mjs";
    internal const string Command = "node " + Runner;
    internal const string Guidance = "This project supplies an action contract. Implement the ticket and call record_action_checks. " +
        "Select actions in a meaningful order, including repetitions and empty effects where required. Exercise every declared action. " +
        "The provided verify-action-checks.mjs measures new observations for each action. Keep the supplied adapter and runner intact. " +
        "The controller runs node verify-action-checks.mjs on submission.";

    internal static async Task<ActionVerification?> OpenAsync(string root, CancellationToken token)
    {
        string adapter = Path.Combine(root, Adapter);
        if (!File.Exists(Path.Combine(root, Contract))) return null;
        var original = await ReadAsync(adapter, token);
        var contract = await ReadAsync(Path.Combine(root, Contract), token);
        using var resource = typeof(ActionVerification).Assembly.GetManifestResourceStream(Runner)!;
        using var reader = new StreamReader(resource);
        var runner = await reader.ReadToEndAsync(token);
        var path = Path.Combine(root, Runner);
        if (!Path.Exists(path))
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(runner), token);
        }
        else if (await ReadAsync(path, token) != runner)
            throw new InvalidOperationException("The project already has a different " + Runner + ". The project owner must resolve the filename collision.");
        return new(root, original, contract, runner);
    }

    public override string Name => "record_action_checks";
    public override string Description => "Write executable checks. Each row selects an action and exactly the new effects it should produce.";
    private static string[] Choices(string contract, string key)
    {
        var values = JsonSerializer.Deserialize<JsonElement>(contract).GetProperty(key).Deserialize<string[]>();
        if (values is null || values.Length > 128 || key == "actions" && values.Length == 0 ||
            values.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128) || values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw new InvalidOperationException("Invalid action contract vocabulary: " + key);
        return values;
    }
    private readonly string[] actions = Choices(contractSource, "actions"), effects = Choices(contractSource, "effects");
    public override JsonElement JsonSchema => JsonSerializer.SerializeToElement(new { type = "object", additionalProperties = false,
        required = new[] { "checks" }, properties = new { checks = new { type = "array", minItems = 1, maxItems = 128, items = new {
            type = "object", additionalProperties = false, required = new[] { "action", "expectedNew" }, properties = new {
                action = new { type = "string", @enum = actions },
                expectedNew = new { type = "array", maxItems = effects.Length == 0 ? 0 : 128, items = effects.Length == 0
                    ? (object)new { type = "string" } : new { type = "string", @enum = effects } } } } } } });

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken token)
    {
        if (!arguments.TryGetValue("checks", out var input)) return "Missing checks.";
        var rows = JsonSerializer.SerializeToElement(input);
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() is < 1 or > 128 || rows.EnumerateArray().Any(row =>
            row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("action", out var a) || a.ValueKind != JsonValueKind.String ||
            !actions.Contains(a.GetString()) || !row.TryGetProperty("expectedNew", out var e) || e.ValueKind != JsonValueKind.Array ||
            e.GetArrayLength() > 128 || e.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String || !effects.Contains(v.GetString()))))
            return "Use actions and effects from the supplied contract.";
        var file = Path.Combine(root, "action-checks.json");
        var temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new { checks = rows }, new JsonSerializerOptions { WriteIndented = true }), token);
            File.Move(temp, file, overwrite: true);
        }
        finally { File.Delete(temp); }
        return "Recorded action-checks.json.";
    }

    private static async Task<string> ReadAsync(string path, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > 128_000)
            throw new InvalidOperationException("The action verification file must be a regular workspace file under 128 KB: " + info.Name);
        return await File.ReadAllTextAsync(path, token);
    }

    internal async Task<SoftwareDevelopmentOutcome> VerifyAsync(SoftwareDevelopmentOutcome report, WorkspaceProgress progress,
        BoundedWorkspaceShell shell, DevelopmentWorkflow workflow, CancellationToken token)
    {
        if (await ReadAsync(Path.Combine(root, Contract), token) != contractSource || await ReadAsync(Path.Combine(root, Adapter), token) != adapterSource || await ReadAsync(Path.Combine(root, Runner), token) != runner)
            throw new InvalidOperationException("The submitted candidate changed its supplied action verification adapter or runner.");
        var fingerprint = WorkspaceValidation.SourceFingerprint(root);
        var result = await progress.RunShellCoreAsync(shell, Command, token);
        if (WorkspaceValidation.SourceFingerprint(root) != fingerprint)
            throw new InvalidOperationException("The action verifier changed source while measuring the submitted candidate.");
        if (!result.Succeeded || !result.Output.Contains("ACTION_CHECKS_PASSED ", StringComparison.Ordinal))
        {
            var reason = "Action verification failed. Correct the implementation or its expected effects against the ticket.\n" +
                result.Output[..Math.Min(2048, result.Output.Length)];
            if (!await workflow.TryOfferActionCorrectionAsync(token)) throw new InvalidOperationException("Action verification still failed after one revision. " + reason);
            throw new ImplementationOutcomeException(reason, allowImplementationRepair: true);
        }
        return report with { Validations = [..report.Validations.Where(v => v.Command != Command), new(Command, true, 0, result.Output)] };
    }
}
