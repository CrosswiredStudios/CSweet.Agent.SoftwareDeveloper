using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

public sealed class ModelCallPhaseTests
{
    [Fact]
    public async Task Calls_use_the_default_kind_until_a_phase_is_set_and_reuse_one_client_per_kind()
    {
        var created = new List<string>();
        var answered = new List<string>();
        using var client = new PhasedChatClient(ModelCallKinds.Planning, (kind, _) =>
        {
            created.Add(kind);
            return Task.FromResult<IChatClient>(new KindClient(kind, answered, _ => { }));
        });
        await client.PrepareAsync(default);
        await client.GetResponseAsync("first");
        await InPhaseAsync(ModelCallKinds.Finalization, () => client.GetResponseAsync("second"));
        await InPhaseAsync(ModelCallKinds.Finalization, async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync("third")) { }
        });
        await client.GetResponseAsync("fourth");
        Assert.Equal([ModelCallKinds.Planning, ModelCallKinds.Finalization], created);
        Assert.Equal([ModelCallKinds.Planning, ModelCallKinds.Finalization, ModelCallKinds.Finalization, ModelCallKinds.Planning], answered);
    }

    [Fact]
    public async Task A_phase_set_inside_an_async_method_does_not_leak_to_its_caller()
    {
        await InPhaseAsync(ModelCallKinds.Repair, () => Task.CompletedTask);
        Assert.Null(ModelCallPhase.Current);
    }

    [Fact]
    public async Task A_failed_client_creation_is_retried_on_the_next_call()
    {
        var attempts = 0;
        using var client = new PhasedChatClient(ModelCallKinds.Implementation, (kind, _) =>
            ++attempts == 1
                ? throw new OperationalDevelopmentException("The configured coding model is unavailable.")
                : Task.FromResult<IChatClient>(new KindClient(kind, [], _ => { })));
        await Assert.ThrowsAsync<OperationalDevelopmentException>(() => client.PrepareAsync(default));
        await client.GetResponseAsync("retry");
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task Implementation_turns_are_tagged_by_what_prompted_them()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-phases-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var answered = new List<string>();
            // Five turns end without an outcome; the sixth, the finalization turn, writes it.
            void Respond(string kind)
            {
                if (answered.Count == 6)
                {
                    Directory.CreateDirectory(Path.Combine(root, ".csweet"));
                    File.WriteAllText(Path.Combine(root, ".csweet", "outcome.json"), "{}");
                }
            }
            using var client = new PhasedChatClient(ModelCallKinds.Implementation,
                (kind, _) => Task.FromResult<IChatClient>(new KindClient(kind, answered, Respond)));
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            var harness = client.AsHarnessAgent(SoftwareDeveloperHarness.CreateOptions("Daniel", root, shell, null));
            await SoftwareDeveloperHarness.RunImplementationAsync(harness, await harness.CreateSessionAsync(), "Implement", root, default);
            Assert.Equal([ModelCallKinds.Implementation, ModelCallKinds.Continuation, ModelCallKinds.Continuation,
                ModelCallKinds.Continuation, ModelCallKinds.Continuation, ModelCallKinds.Finalization], answered);
            Assert.Null(ModelCallPhase.Current);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task A_caller_can_name_the_run()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-phases-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var answered = new List<string>();
            using var client = new PhasedChatClient(ModelCallKinds.Implementation, (kind, _) =>
                Task.FromResult<IChatClient>(new KindClient(kind, answered, _ =>
                {
                    Directory.CreateDirectory(Path.Combine(root, ".csweet"));
                    File.WriteAllText(Path.Combine(root, ".csweet", "outcome.json"), "{}");
                })));
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            var harness = client.AsHarnessAgent(SoftwareDeveloperHarness.CreateOptions("Daniel", root, shell, null));
            await InPhaseAsync(ModelCallKinds.Repair, async () =>
                await SoftwareDeveloperHarness.RunImplementationAsync(harness, await harness.CreateSessionAsync(), "Repair", root, default));
            Assert.Equal([ModelCallKinds.Repair], answered);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task InPhaseAsync(string kind, Func<Task> action)
    {
        ModelCallPhase.Set(kind);
        await action();
    }

    private sealed class KindClient(string kind, List<string> answered, Action<string> respond) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            answered.Add(kind);
            respond(kind);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Working on it.")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
                yield return update;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
