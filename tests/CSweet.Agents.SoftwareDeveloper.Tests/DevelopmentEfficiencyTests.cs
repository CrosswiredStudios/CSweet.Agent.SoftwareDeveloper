using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using CSweet.WorkManagement.Contracts;
using System.Text.Json;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

public sealed class DevelopmentEfficiencyTests
{
    [Fact]
    public void Assignment_repeats_neither_the_description_nor_identical_requirements()
    {
        var item = JsonSerializer.Deserialize<WorkItem>("{}")! with
        {
            Title = "Small scaffold", Description = "Render the accepted scaffold.",
            Development = new(Guid.NewGuid(), "linux", ["Render the accepted scaffold.", "Keep the pin.", "Keep the pin."], ["Canvas visible"])
        };
        var prompt = AssignedDevelopmentService.BuildAssignmentPrompt(Guid.NewGuid(), item, 1);
        var json = prompt.Split("<assigned_ticket>")[1].Split("</assigned_ticket>")[0];
        using var payload = JsonDocument.Parse(json);
        Assert.Equal(item.Description, payload.RootElement.GetProperty("description").GetString());
        Assert.Equal("Keep the pin.", Assert.Single(payload.RootElement.GetProperty("requirements").EnumerateArray()).GetString());
        Assert.Equal("Canvas visible", Assert.Single(payload.RootElement.GetProperty("acceptanceCriteria").EnumerateArray()).GetString());
    }

#pragma warning disable MAAI001
    [Fact]
    public async Task Workspace_search_preserves_scope_and_locations_independent_of_matching_line_size()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new Utf8WorkspaceFileStore(root.FullName);
            await store.WriteAsync("outside.ts", "needle");
            await store.WriteAsync("code/unrelated.md", "needle");
            await store.WriteAsync("code/only.ts", "NEEDLE\nneedle\nother\nneedle needle");
            async Task<string> LocateAsync()
            {
                var match = Assert.Single(await store.SearchAsync("code", "need[l]e", "*.ts", true));
                // The provider prepends the search directory when exposing this store result.
                Assert.Equal("only.ts", match.FileName);
                Assert.Empty(match.MatchingLines);
                return match.Snippet;
            }
            var small = await LocateAsync();
            Assert.Equal("Matching lines: 1-2, 4", small);
            await store.WriteAsync("code/only.ts", "NEEDLE\nneedle\nother\n" + new string('z', 3_653_903) + "needle");
            Assert.Equal(small, await LocateAsync());
            await store.WriteAsync("code/only.ts", string.Concat(Enumerable.Repeat("needle\n", 18000)));
            Assert.Equal("Matching lines: 1-18000", await LocateAsync());
            Assert.Empty(await store.SearchAsync("code", "absent", "*.ts", true));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Focused_search_centers_long_line_excerpts_on_the_requested_symbols()
    {
        var filler = new string('z', 12000);
        var line = $"unrelated{filler}firstSymbol nearby{filler}unrelated{filler}lastSymbol";
        var result = SourceInspection.Context(line, ["nearby", "lastSymbol", "firstSymbol"], 1, default);
        Assert.Contains("1: …", result);
        Assert.Contains("firstSymbol nearby", result);
        Assert.EndsWith("lastSymbol", result.TrimEnd());
        Assert.DoesNotContain("unrelated", result);
        Assert.Equal(2, result.Split("firstSymbol nearby").Length);
    }

    [Fact]
    public void Numbered_shell_lookups_keep_locations_without_replaying_the_line_or_altering_validation()
    {
        var raw = "2:unrelatedPayload\n3:needle\n8:needle";
        var result = new Microsoft.Agents.AI.Tools.Shell.ShellResult(raw, "", 0, TimeSpan.Zero, false);
        const string command = "rg -n needle config.json";
        var displayed = SourceInspection.FormatForModel(command, result, default);
        Assert.Contains("2-3, 8", displayed);
        Assert.DoesNotContain("unrelatedPayload", displayed);
        Assert.Equal(raw, result.Stdout);
        Assert.Contains("unrelatedPayload", SourceInspection.FormatForModel(command + " | sort", result, default));
        Assert.Contains("unrelatedPayload", SourceInspection.FormatForModel("npm test", result, default));
        Assert.True(SearchHistory.IsSearch(new FunctionCallContent("lookup", "execute_workspace_command",
            new Dictionary<string, object?> { ["command"] = command })));
    }

    [Fact]
    public void Only_current_search_results_are_sent_even_for_mixed_batches_and_reused_call_ids()
    {
        var reasoning = new TextReasoningContent("Keep the interface.");
        var validation = new FunctionResultContent("check", "passing verification");
        var old = new FunctionResultContent("search", "old matching lines");
        var fresh = new FunctionResultContent("search", "fresh excerpt");
        var history = new List<ChatMessage>
        {
            new(ChatRole.Assistant, [reasoning, new FunctionCallContent("search", "file_access_grep"),
                new FunctionCallContent("check", "execute_workspace_command")]),
            new(ChatRole.Tool, [validation, old]),
            new(ChatRole.Assistant, [new FunctionCallContent("search", "search_source_context")]),
            new(ChatRole.Tool, [fresh])
        };
        var request = SearchHistory.ForModel(history);
        Assert.Same(history[0], request[0]);
        Assert.Same(validation, request[1].Contents[0]);
        var retired = Assert.IsType<FunctionResultContent>(request[1].Contents[1]);
        Assert.Equal("search", retired.CallId);
        Assert.Equal(SearchHistory.Retired, retired.Result);
        Assert.Same(fresh, request[3].Contents[0]);
        Assert.Same(old, history[1].Contents[1]);
        history.Add(new(ChatRole.User, "Continue from the checkpoint."));
        var resumed = SearchHistory.ForModel(history);
        Assert.Equal(SearchHistory.Retired, Assert.IsType<FunctionResultContent>(resumed[3].Contents[0]).Result);
    }

    [Fact]
    public async Task Completed_reasoning_is_retired_before_clipping_source_and_preserves_recent_protocol()
    {
        var history = new CompactionMessageIndex([], null);
        history.AddGroup(CompactionGroupKind.System, [new(ChatRole.System, "Review required")], null);
        history.AddGroup(CompactionGroupKind.User, [new(ChatRole.User, "Preserve finding R1.1")], 0);
        var file = new string('a', 3500) + "function checkDependencyReferences(root)" + new string('b', 3500);
        for (var i = 0; i < 6; i++)
            history.AddGroup(CompactionGroupKind.ToolCall, [
                new(ChatRole.Assistant, [new TextReasoningContent($"trace-{i} " + new string('x', 65_000)),
                    new TextContent($"Decision {i}"), new FunctionCallContent($"call-{i}", "file_access_read",
                        new Dictionary<string, object?> { ["fileName"] = "verify.mjs" })]),
                new(ChatRole.Tool, [new FunctionResultContent($"call-{i}", i == 0 ? file : "ok")])], 0);
        var strategy = DevelopmentEfficiency.ToolHistory(128_000);
        Assert.True(await strategy.CompactAsync(history));
        var kept = history.GetIncludedMessages();
        var output = string.Join("\n", kept.Select(m => m.Text));
        Assert.Contains("Review required", output);
        Assert.Contains("Preserve finding R1.1", output);
        Assert.Contains("Decision 0", output);
        Assert.Contains(file, output);
        Assert.DoesNotContain("trace-", output);
        var parts = kept.SelectMany(m => m.Contents).ToArray();
        Assert.Equal(["call-4", "call-5"], parts.OfType<FunctionCallContent>().Select(c => c.CallId));
        Assert.Equal(["call-4", "call-5"], parts.OfType<FunctionResultContent>().Select(r => r.CallId));
        Assert.Equal(["trace-4", "trace-5"], parts.OfType<TextReasoningContent>().Select(c => c.Text[..7]));
        Assert.False(await strategy.CompactAsync(history));
    }

    [Fact]
    public async Task Evicting_old_observations_preserves_decisions_and_unfinished_calls()
    {
        var history = new CompactionMessageIndex([], null);
        var trace = new TextReasoningContent(new string('x', 4000));
        history.AddGroup(CompactionGroupKind.AssistantText, [new(ChatRole.Assistant,
            [trace, new TextContent("Keep the interface.")])], 0);
        history.AddGroup(CompactionGroupKind.ToolCall, [
            new(ChatRole.Assistant, [trace, new TextContent("Keep the test."), new FunctionCallContent("old", "file_access_read")]),
            new(ChatRole.Tool, [new FunctionResultContent("old", "obsolete source" + new string('x', 8000))])], 0);
        history.AddGroup(CompactionGroupKind.User, [new(ChatRole.User, "Check the fix.")], 1);
        history.AddGroup(CompactionGroupKind.ToolCall, [new(ChatRole.Assistant,
            [trace, new FunctionCallContent("pending", "file_access_read")])], 1);
        Assert.True(await DevelopmentEfficiency.ToolHistory(2000).CompactAsync(history));
        var kept = history.GetIncludedMessages().ToArray();
        Assert.Contains(kept, m => m.Text == "Keep the interface.");
        Assert.Contains(kept, m => m.Text == "Keep the test.");
        Assert.DoesNotContain(kept, m => m.Text.Contains("obsolete source"));
        Assert.Equal("pending", Assert.Single(kept.SelectMany(m => m.Contents).OfType<FunctionCallContent>()).CallId);
        Assert.Same(trace, Assert.Single(kept.SelectMany(m => m.Contents).OfType<TextReasoningContent>()));
    }

    [Fact]
    public async Task Large_tool_history_shrinks_without_removing_assistant_reasoning_or_recent_evidence()
    {
        const string accepted = "Accepted direction: Phaser 2D; Chromium only. Criterion A: exact pin. Criterion B: lockfile. Review finding R1.1 remains required.";
        var history = new CompactionMessageIndex([], null);
        history.AddGroup(CompactionGroupKind.System, [new(ChatRole.System, "Never bypass reviews.")], null);
        history.AddGroup(CompactionGroupKind.User, [new(ChatRole.User, accepted)], 0);
        for (var index = 0; index < 14; index++)
        {
            history.AddGroup(CompactionGroupKind.ToolCall, [
                new(ChatRole.Assistant, [new TextReasoningContent($"Inspect file {index}."), new FunctionCallContent("call-" + index, "file_access_read", new Dictionary<string, object?> { ["fileName"] = "source-" + index })]),
                new(ChatRole.Tool, [new FunctionResultContent("call-" + index, "tool-" + index + ":" + new string('x', 80_000))])], 0);
        }
        var before = history.IncludedTokenCount;
        Assert.True(await DevelopmentEfficiency.ToolHistory(128_000).CompactAsync(history));
        Assert.True(history.IncludedTokenCount < before * 0.6);
        Assert.InRange(history.IncludedTokenCount, 1, 64_000);
        var retained = history.GetIncludedMessages();
        Assert.Contains(retained, x => x.Role == ChatRole.User && x.Text == accepted);
        Assert.Contains(retained, x => x.Role == ChatRole.System && x.Text == "Never bypass reviews.");
        var assistants = retained.Where(message => message.Role == ChatRole.Assistant).ToArray();
        Assert.Equal(14, assistants.Length);
        for (var index = 0; index < assistants.Length; index++)
        {
            Assert.Equal($"Inspect file {index}.", Assert.Single(assistants[index].Contents.OfType<TextReasoningContent>()).Text);
            Assert.Equal($"call-{index}", Assert.Single(assistants[index].Contents.OfType<FunctionCallContent>()).CallId);
        }
        var results = retained.SelectMany(message => message.Contents).OfType<FunctionResultContent>().ToArray();
        Assert.Equal(assistants.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Select(call => call.CallId),
            results.Select(result => result.CallId));
        Assert.Contains("Older tool detail abbreviated", Assert.IsType<string>(results[0].Result));
        Assert.Equal("tool-13:" + new string('x', 80_000), results[^1].Result);
        var after = history.IncludedTokenCount;
        Assert.False(await DevelopmentEfficiency.ToolHistory(128_000).CompactAsync(history));
        Assert.Equal(after, history.IncludedTokenCount);
    }

    private static void AddInspections(CompactionMessageIndex history, int first, int count, int resultCharacters)
    {
        for (var index = first; index < first + count; index++)
            history.AddGroup(CompactionGroupKind.ToolCall, [
                new(ChatRole.Assistant, [new FunctionCallContent("call-" + index, "inspect", new Dictionary<string, object?>())]),
                new(ChatRole.Tool, [new FunctionResultContent("call-" + index, new string('x', resultCharacters) + "retained-" + index)])], 0);
    }

    [Fact]
    public async Task Coding_history_stays_whole_until_half_the_input_budget()
    {
        // The earlier fixed 32k-token trigger shortened this history under a 128k budget.
        var history = new CompactionMessageIndex([], null);
        AddInspections(history, 0, 14, 14_000);
        var before = history.IncludedTokenCount;
        Assert.InRange(before, 32_001, 63_999);
        Assert.False(await DevelopmentEfficiency.ToolHistory(128_000).CompactAsync(history));
        Assert.Equal(before, history.IncludedTokenCount);

        AddInspections(history, 14, 6, 14_000);
        Assert.True(history.IncludedTokenCount > 64_000);
        Assert.True(await DevelopmentEfficiency.ToolHistory(128_000).CompactAsync(history));
        Assert.InRange(history.IncludedTokenCount, 1, 64_000);
        Assert.Equal(20, history.GetIncludedMessages().Count(message => message.Role == ChatRole.Assistant));
    }

    [Fact]
    public async Task Oldest_tool_calls_are_dropped_near_the_budget_while_the_assignment_and_latest_work_stay()
    {
        const string assignment = "Implement the accepted ticket and keep review finding R1.1.";
        var history = new CompactionMessageIndex([], null);
        history.AddGroup(CompactionGroupKind.System, [new(ChatRole.System, "Never bypass reviews.")], null);
        history.AddGroup(CompactionGroupKind.User, [new(ChatRole.User, assignment)], 0);
        // Results below the shortening size, so only dropping whole calls can bring the history down.
        AddInspections(history, 0, 150, 900);
        Assert.True(history.IncludedTokenCount > 32_000);

        Assert.True(await DevelopmentEfficiency.ToolHistory(40_000).CompactAsync(history)); // drop above 32k
        Assert.InRange(history.IncludedTokenCount, 1, 32_000);
        var retained = history.GetIncludedMessages();
        Assert.Contains(retained, message => message.Role == ChatRole.User && message.Text == assignment);
        Assert.Contains(retained, message => message.Role == ChatRole.System && message.Text == "Never bypass reviews.");
        var calls = retained.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Select(call => call.CallId).ToArray();
        Assert.Equal(calls, retained.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Select(result => result.CallId));
        Assert.DoesNotContain("call-0", calls);
        Assert.Equal("call-149", calls[^1]);
    }

    [Fact]
    public void Context_budget_halves_after_an_overflow_down_to_a_floor()
    {
        var budget = new ContextBudget(128_000);
        Assert.Equal(64_000, budget.ToolOutputTokens);
        Assert.Equal(102_400, budget.EvictionTokens);
        Assert.True(budget.Reduce());
        Assert.Equal(64_000, budget.InputTokens);
        Assert.True(budget.Reduce());
        Assert.True(budget.Reduce());
        Assert.True(budget.Reduce());
        Assert.Equal(ContextBudget.MinimumInputTokens, budget.InputTokens);
        Assert.False(budget.CanReduce);
        Assert.False(budget.Reduce());
    }

    [Fact]
    public async Task A_halved_budget_compacts_history_that_fit_before()
    {
        var budget = new ContextBudget(128_000);
        var strategy = DevelopmentEfficiency.ToolHistory(budget);
        var history = new CompactionMessageIndex([], null);
        AddInspections(history, 0, 14, 14_000);
        Assert.False(await strategy.CompactAsync(history));
        Assert.True(budget.Reduce());
        Assert.True(await strategy.CompactAsync(history));
        Assert.InRange(history.IncludedTokenCount, 1, 32_000);
    }

    [Fact]
    public async Task Small_history_is_unchanged_and_configured_generation_budgets_are_retained()
    {
        var history = new CompactionMessageIndex([], null);
        history.AddGroup(CompactionGroupKind.User, [new(ChatRole.User, "Complete every accepted criterion.")], 0);
        Assert.False(await DevelopmentEfficiency.ToolHistory(128_000).CompactAsync(history));
        var root = Path.Combine(Path.GetTempPath(), "csweet-efficiency-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            var options = SoftwareDeveloperHarness.CreateOptions("Daniel", root, shell, null, 256_000, 128_000);
            Assert.Equal(256_000, options.MaxContextWindowTokens);
            Assert.Equal(128_000, options.MaxOutputTokens);
            Assert.NotNull(options.CompactionStrategy);
            Assert.Contains("smallest set of executable checks", options.ChatOptions!.Instructions);
            Assert.Contains("never removes an acceptance criterion", options.ChatOptions.Instructions);
        }
        finally { Directory.Delete(root, true); }
    }
#pragma warning restore MAAI001
}
