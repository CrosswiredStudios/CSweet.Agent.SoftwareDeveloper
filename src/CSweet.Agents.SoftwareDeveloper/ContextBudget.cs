using Microsoft.Agents.AI.Compaction;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>
/// The input-token budget for one coding run: the configured context window minus the output budget. History is
/// compacted against it, and it halves after a provider reports a context overflow, because the configured window can
/// be larger than the model's real one.
/// </summary>
internal sealed class ContextBudget
{
    /// <summary>Reductions stop here; a smaller budget would not leave room for the assignment and recent work.</summary>
    internal const int MinimumInputTokens = 8_000;
    private int _inputTokens;

    internal ContextBudget(int inputTokens) => _inputTokens = Math.Max(1, inputTokens);

    internal int InputTokens => Volatile.Read(ref _inputTokens);

#pragma warning disable MAAI001
    /// <summary>Older tool output is shortened above this many tokens (the framework's tool-eviction threshold).</summary>
    internal int ToolOutputTokens => (int)(InputTokens * ContextWindowCompactionStrategy.DefaultToolEvictionThreshold);

    /// <summary>Whole older tool calls are dropped above this many tokens (the framework's truncation threshold).</summary>
    internal int EvictionTokens => (int)(InputTokens * ContextWindowCompactionStrategy.DefaultTruncationThreshold);
#pragma warning restore MAAI001

    internal bool CanReduce => InputTokens > MinimumInputTokens;

    /// <summary>Halves the budget for the rest of the run. Returns false when it is already at the floor.</summary>
    internal bool Reduce()
    {
        while (true)
        {
            var current = InputTokens;
            if (current <= MinimumInputTokens) return false;
            var next = Math.Max(MinimumInputTokens, current / 2);
            if (Interlocked.CompareExchange(ref _inputTokens, next, current) == current) return true;
        }
    }
}
