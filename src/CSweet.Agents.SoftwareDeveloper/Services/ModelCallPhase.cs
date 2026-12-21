using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Invocation kinds recorded on each model call's run log, so time and tokens can be grouped by purpose.</summary>
internal static class ModelCallKinds
{
    internal const string General = "agent-inference";
    internal const string Implementation = "development-implementation";
    internal const string Continuation = "development-continuation";
    internal const string Finalization = "development-finalization";
    internal const string Repair = "development-repair";
    internal const string ContextRecovery = "development-context-recovery";
    internal const string OutputRecovery = "development-output-recovery";
    internal const string ProgressRecovery = "development-progress-recovery";
    internal const string TransportRecovery = "development-transport-recovery";
    internal const string Planning = "development-planning";
    internal const string Intake = "development-intake";
    internal const string ProjectIntake = "project-intake";
    internal const string Estimate = "production-estimate";
    internal const string Discussion = "ticket-discussion";
    internal const string ArtifactDelivery = "artifact-delivery";
}

/// <summary>
/// The phase of the current implementation loop. It flows with the async call into the harness, so the tool loop's
/// model calls are tagged without changing the harness API. Setting it inside an async method does not leak to the caller.
/// </summary>
internal static class ModelCallPhase
{
    private static readonly AsyncLocal<string?> Phase = new();
    internal static string? Current => Phase.Value;
    internal static void Set(string? kind) => Phase.Value = kind;
}

/// <summary>
/// Sends each call through a platform client created for the current phase's invocation kind. The kind is fixed when
/// a platform client is created, and the harness keeps one client for the whole run, so one client is kept per kind.
/// </summary>
internal sealed class PhasedChatClient(string defaultKind, Func<string, CancellationToken, Task<IChatClient>> create) : IChatClient
{
    private readonly ConcurrentDictionary<string, Lazy<Task<IChatClient>>> _clients = new(StringComparer.Ordinal);

    internal string Kind => ModelCallPhase.Current ?? defaultKind;

    /// <summary>Creates the default client now, so an unavailable model fails before any work starts.</summary>
    internal Task PrepareAsync(CancellationToken cancellationToken) => ClientAsync(defaultKind, cancellationToken);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        await (await ClientAsync(Kind, cancellationToken)).GetResponseAsync(SearchHistory.ForModel(messages), options, cancellationToken);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var client = await ClientAsync(Kind, cancellationToken);
        await foreach (var update in client.GetStreamingResponseAsync(SearchHistory.ForModel(messages), options, cancellationToken))
            yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : Created(defaultKind)?.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        foreach (var kind in _clients.Keys) Created(kind)?.Dispose();
    }

    private IChatClient? Created(string kind) =>
        _clients.TryGetValue(kind, out var entry) && entry.IsValueCreated && entry.Value.IsCompletedSuccessfully ? entry.Value.Result : null;

    private async Task<IChatClient> ClientAsync(string kind, CancellationToken cancellationToken)
    {
        var entry = _clients.GetOrAdd(kind, value => new(() => create(value, cancellationToken)));
        try { return await entry.Value; }
        catch
        {
            // A failed creation is not cached; the next call tries again.
            _clients.TryRemove(new KeyValuePair<string, Lazy<Task<IChatClient>>>(kind, entry));
            throw;
        }
    }
}
