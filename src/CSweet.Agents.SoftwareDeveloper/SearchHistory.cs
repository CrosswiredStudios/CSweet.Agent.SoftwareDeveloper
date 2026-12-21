using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

internal static class SearchHistory
{
    internal const string Retired = "Earlier search consumed. Search current files again if needed.";

    internal static bool IsSearch(string name) => name is "file_access_grep" or "search_source_context";

    internal static bool IsSearch(FunctionCallContent call) => IsSearch(call.Name) ||
        call.Name == "execute_workspace_command" && call.Arguments?.TryGetValue("command", out var command) == true &&
        command?.ToString() is { } text && SourceInspection.IsSymbolLookup(text);

    // The harness can keep recent exchanges even below its compaction threshold. Only the
    // response consuming a tool batch needs its search data. Keep call IDs, reasoning and
    // sibling tool results intact, including when multiple results share a message.
    internal static IReadOnlyList<ChatMessage> ForModel(IEnumerable<ChatMessage> messages)
    {
        var request = messages.ToList();
        var boundary = request.FindLastIndex(m => m.Role == ChatRole.Assistant || m.Role == ChatRole.User);
        var searches = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < boundary; i++)
        {
            var message = request[i];
            foreach (var call in message.Contents.OfType<FunctionCallContent>())
                if (IsSearch(call)) searches.Add(call.CallId);

            if (searches.Count == 0) continue;
            List<AIContent>? replacement = null;
            for (var j = 0; j < message.Contents.Count; j++)
            {
                if (message.Contents[j] is not FunctionResultContent result || !searches.Remove(result.CallId)) continue;
                replacement ??= [.. message.Contents];
                replacement[j] = new FunctionResultContent(result.CallId, Retired);
            }
            if (replacement is null) continue;
            request[i] = message.Clone();
            request[i].RawRepresentation = null;
            request[i].Contents = replacement;
        }
        return request;
    }
}
