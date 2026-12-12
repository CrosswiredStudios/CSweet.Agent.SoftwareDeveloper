using System.Runtime.CompilerServices;
using System.Text;
using CSweet.Agent.SDK;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed class IncompleteGenerationException(string code, string? checkpoint = null) : Exception(
    (code == GenerationGuard.Repetition ? "The model repeatedly generated the same reasoning." :
        "The model reached its output limit before completing the response.") +
    " Coding stopped. Check provider generation and tool parsing before resuming from saved source.")
{
    internal string Code => code;
    internal string? Checkpoint => checkpoint;

    internal static string? CodeFor(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException or WorkspaceCheckpointException or UnauthorizedAccessException) return null;
            if (current is IncompleteGenerationException incomplete) return incomplete.Code;
            if (current is PlatformCapabilityException platform)
                return platform is { Capability: PlatformCapabilities.LlmChatStream, FailureCode: GenerationGuard.Length,
                    Code: PlatformCapabilityErrorCode.Unavailable } ? GenerationGuard.Length : null;
        }
        return null;
    }
}

internal static class GenerationGuard
{
    internal const string Length = "llm.output_incomplete";
    internal const string Repetition = "development.repeated_reasoning";

    // Detect exact loops in reasoning before the first usable output. No time limit or
    // generation ceiling. Never classify code, tool arguments or a long unique analysis.
    internal static async IAsyncEnumerable<ChatResponseUpdate> Observe(
        IAsyncEnumerable<ChatResponseUpdate> stream, [EnumeratorCancellation] CancellationToken token)
    {
        const int window = 16_384;
        StringBuilder? reasoning = new();
        var truncated = false;
        await foreach (var update in stream.WithCancellation(token))
        {
            token.ThrowIfCancellationRequested();
            truncated |= update.FinishReason == ChatFinishReason.Length;
            if (update.Contents.Any(c => c is FunctionCallContent || c is TextContent t && !string.IsNullOrWhiteSpace(t.Text)))
                reasoning = null;
            if (reasoning is not null)
            {
                foreach (var part in update.Contents.OfType<TextReasoningContent>())
                {
                    reasoning.Append(part.Text);
                    while (reasoning.Length >= window)
                    {
                        var block = reasoning.ToString(0, window);
                        // A prior occurrence of the entire prefix within one eighth of this
                        // window proves at least eight consecutive copies, across chunk boundaries.
                        if (block.AsSpan(1).IndexOf(block.AsSpan(0, window - window / 8), StringComparison.Ordinal) >= 0)
                            throw new IncompleteGenerationException(Repetition);
                        reasoning.Remove(0, window / 2);
                    }
                }
            }
            // Drain terminal usage and the broker's typed failure before returning to the tool loop.
            if (!truncated) yield return update;
        }
        token.ThrowIfCancellationRequested();
        if (truncated) throw new IncompleteGenerationException(Length);
    }
}
