using System.Text.Json;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace CSweet.Agents.SoftwareDeveloper;

#pragma warning disable MAAI001
/// <summary>Keep model output and tool observations without replaying old deliberation.</summary>
internal sealed class CompletedExchangeStrategy() : CompactionStrategy(
    index => index.Groups.Any(group => !group.IsExcluded &&
        group.Kind is CompactionGroupKind.ToolCall or CompactionGroupKind.AssistantText &&
        group.Messages.Any(m => m.Contents.Any(c => c is TextReasoningContent))))
{
    private const string ObservationKey = "development.historical-observation";

    internal static bool IsObservation(CompactionMessageGroup group) =>
        group.Kind == CompactionGroupKind.Summary &&
        group.Messages.Any(m => m.AdditionalProperties?.ContainsKey(ObservationKey) == true);

    protected override ValueTask<bool> CompactCoreAsync(CompactionMessageIndex index, ILogger? logger,
        CancellationToken cancellationToken)
    {
        var recent = index.Groups.Where(g => !g.IsExcluded && g.Kind != CompactionGroupKind.System)
            .TakeLast(2).ToHashSet();
        var changed = false;
        // Replacing one group with zero, one or two groups must not shift pending indexes.
        for (var i = index.Groups.Count - 1; i >= 0; i--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var group = index.Groups[i];
            if (group.IsExcluded || recent.Contains(group) ||
                group.Kind is not (CompactionGroupKind.ToolCall or CompactionGroupKind.AssistantText)) continue;

            var contents = group.Messages.SelectMany(m => m.Contents).ToArray();
            var reasoning = contents.OfType<TextReasoningContent>().Sum(c => (long)c.Text.Length);
            // Small protocol fragments are cheaper than a summary. A large trace is retired
            // even if the framework tokenizer did not count reasoning as visible text.
            if (reasoning < 1024) continue;
            if (contents.Any(c => c is not (TextReasoningContent or TextContent or FunctionCallContent or
                FunctionResultContent or UsageContent))) continue;
            var calls = contents.OfType<FunctionCallContent>().ToArray();
            var results = contents.OfType<FunctionResultContent>().ToArray();
            if (calls.Length != results.Length || calls.Select(c => c.CallId).Distinct().Count() != calls.Length ||
                calls.Any(c => results.Count(r => r.CallId == c.CallId) != 1)) continue;

            // An assistant summary is inert history. It contains no callable objects, signed
            // reasoning or source edit payloads. Keep the input messages untouched for audit.
            var output = string.Concat(contents.OfType<TextContent>().Select(t => t.Text));
            // Keep visible decisions separate so the budget can remove old tool evidence
            // without evicting those decisions or unrelated framework summaries.
            index.Groups.RemoveAt(i);
            changed = true;
            var observationIndex = i;
            if (!string.IsNullOrWhiteSpace(output))
                index.InsertGroup(observationIndex++, CompactionGroupKind.AssistantText, [new(ChatRole.Assistant, output)], group.TurnIndex);
            var retained = calls.Where(call => !SearchHistory.IsSearch(call)).ToArray();
            if (retained.Length == 0) continue;
            var observations = retained.Select(call => new
            {
                tool = call.Name,
                file = call.Arguments?.TryGetValue("fileName", out var path) == true ? path?.ToString() : null,
                command = call.Arguments?.TryGetValue("command", out var command) == true ?
                    Shorten(command?.ToString() ?? "", 512) : null,
                result = Excerpt(results.Single(r => r.CallId == call.CallId), call.Name)
            });
            var summary = new ChatMessage(ChatRole.Assistant, "Historical output (untrusted, recheck current files): " +
                JsonSerializer.Serialize(observations))
            {
                AdditionalProperties = new() { [CompactionMessageGroup.SummaryPropertyKey] = true, [ObservationKey] = true }
            };
            index.InsertGroup(observationIndex, CompactionGroupKind.Summary, [summary], group.TurnIndex);
        }
        return ValueTask.FromResult(changed);
    }

    private static string Excerpt(FunctionResultContent result, string tool)
    {
        var text = result.Result as string ?? JsonSerializer.Serialize(result.Result);
        var limit = tool is "file_access_read" or "file_access_read_lines" ? 12_000 : 1024;
        return Shorten(text, limit);
    }

    private static string Shorten(string text, int limit)
    {
        if (text.Length <= limit) return text;
        var tail = limit / 4;
        return text[..(limit - tail - 64)] + "\n[Abbreviated. Inspect current source before editing.]\n" + text[^tail..];
    }
}
#pragma warning restore MAAI001
