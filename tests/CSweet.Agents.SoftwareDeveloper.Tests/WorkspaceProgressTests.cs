using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace CSweet.Agents.SoftwareDeveloper.Tests;

public sealed class WorkspaceProgressTests
{
    [Theory]
    [InlineData("same", true)]
    [InlineData("source", false)]
    [InlineData("toolchain", false)]
    [InlineData("legacy", false)]
    [InlineData("dependency", false)]
    [InlineData("assignment", false)]
    [InlineData("failed", false)]
    [InlineData("duplicate", false)]
    [InlineData("review", false)]
    [InlineData("restore", false)]
    [InlineData("late-dependency", false)]
    [InlineData("unavailable", false)]
    [InlineData("browser", false)]
    [InlineData("action", false)]
    public async Task Recovery_binds_checks_to_the_assignment_and_inputs(string change, bool reuse)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var runtime = new CSweet.Agent.SDK.AgentTestRuntime { Resources = new(4096, 8192, 0, ToolchainFingerprint: "guest-1") };
            var workspace = new CSweet.Agent.SDK.GitWorkspaceResult(Guid.NewGuid(), Guid.NewGuid(), root.FullName,
                Guid.NewGuid(), "InternalGit", "BranchOnly", new string('a', 40), "Ready", false);
            var executor = new BatchExecutor((_, _) => 0);
            await using var shell = new BoundedWorkspaceShell(executor, TimeSpan.FromSeconds(5));
            WorkspaceProgress Create() => new(workspace.WorkItemId, (_, _) => Task.CompletedTask,
                NullLogger.Instance, workspacePath: root.FullName);
            var original = Create();
            original.Validations.BindCheckpoint(workspace, 1, "stage", runtime.CreateContext(), true);
            if (change == "unavailable")
            {
                using var large = File.Create(Path.Combine(root.CreateSubdirectory("node_modules").FullName, "large"));
                large.SetLength(64L * 1024 * 1024 + 1);
            }
            var command = change switch
            {
                "browser" => "node scripts/verify-browser.mjs",
                "action" => ActionVerification.Command,
                _ => "node scripts/verify-restart.mjs"
            };
            await original.RunShellCoreAsync(shell, command, default);
            var summary = original.Validations.Summary(root.FullName);
            Assert.Single(summary.Validations);
            if (change == "unavailable") Assert.Null(summary.EnvironmentFingerprint);
            if (change == "source") File.WriteAllText(Path.Combine(root.FullName, "game.js"), "changed");
            if (change == "dependency") File.WriteAllText(Path.Combine(root.CreateSubdirectory("node_modules").FullName, "dep"), "changed");
            if (change == "toolchain") runtime.Resources = runtime.Resources! with { ToolchainFingerprint = "guest-2" };
            if (change == "legacy") summary = summary with { EnvironmentFingerprint = null };
            if (change == "failed") summary = summary with { Validations = [new(command, false, 1)] };
            if (change == "duplicate") summary = summary with { Validations = [new(command, true, 0), new(command, false, 1)] };
            var next = Create();
            next.Validations.BindCheckpoint(workspace with { ResumeSummary = summary }, change == "assignment" ? 2 : 1,
                "stage", runtime.CreateContext(), change != "review");
            if (change == "restore") await next.RunShellCoreAsync(shell, "npm ci", default);
            if (change == "late-dependency") File.WriteAllText(Path.Combine(root.CreateSubdirectory("node_modules").FullName, "dep"), "changed");
            var count = executor.Calls;
            var result = await next.RunShellCoreAsync(shell, command, default);
            Assert.True(result.Succeeded);
            Assert.Equal(count + (reuse ? 0 : 1), executor.Calls);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("grep -n launch scene.ts")]
    [InlineData("sed -n '1,2p' scene.ts")]
    public async Task Repeated_single_file_lookups_reuse_only_unchanged_successful_results(string command)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "scene.ts");
            await File.WriteAllTextAsync(path, "const launch = false;\n// adjacent input handler");
            var executor = new BatchExecutor((_, _) => 0);
            await using var shell = new BoundedWorkspaceShell(executor, TimeSpan.FromSeconds(5));
            var progress = new WorkspaceProgress(Guid.NewGuid(), (_, _) => Task.CompletedTask, NullLogger.Instance, workspacePath: root.FullName);
            var first = await progress.RunShellAsync(shell, command, default);
            if (command.StartsWith("grep", StringComparison.Ordinal)) Assert.Contains("2: // adjacent input handler", first);
            Assert.Contains("Reused", await progress.RunShellAsync(shell, command, default));
            Assert.Equal(1, executor.Calls);
            await File.WriteAllTextAsync(path, "const launch = true;");
            await progress.RunShellAsync(shell, command, default);
            Assert.Equal(2, executor.Calls);
            await progress.RunShellAsync(shell, command + " > saved.txt", default);
            await progress.RunShellAsync(shell, command + " > saved.txt", default);
            Assert.Equal(4, executor.Calls);
        }
        finally { root.Delete(true); }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Command_batch_retains_individual_receipts_and_checkpoints_before_each_next_command(bool fail)
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-batch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var checkpoints = 0;
            var executor = new BatchExecutor((call, command) =>
            {
                Assert.Equal(call - 1, checkpoints);
                return command == "npm test" && fail ? 1 : 0;
            });
            await using var shell = new BoundedWorkspaceShell(executor, TimeSpan.FromSeconds(1));
            var progress = new WorkspaceProgress(Guid.NewGuid(), (_, _) => Task.CompletedTask, NullLogger.Instance, workspacePath: root);
            var result = await progress.RunShellBatchAsync(shell, ["npm ci", "npm test", "npm run check"],
                _ => { checkpoints++; return Task.CompletedTask; }, default);
            Assert.Equal(fail ? 2 : 3, executor.Calls);
            Assert.Equal(executor.Calls, checkpoints);
            Assert.Equal(executor.Calls, progress.Validations.Summary(root).Validations.Count);
            if (fail) Assert.Contains("1 later commands did not run", result);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Batch_rejects_chaining_before_execution_and_stops_on_checkpoint_failure_or_cancellation()
    {
        var executor = new BatchExecutor((_, _) => 0);
        await using var shell = new BoundedWorkspaceShell(executor, TimeSpan.FromSeconds(1));
        var progress = new WorkspaceProgress(Guid.NewGuid(), (_, _) => Task.CompletedTask, NullLogger.Instance);
        Assert.Contains("No commands ran", await progress.RunShellBatchAsync(shell, ["npm ci", "npm test || true"], _ => Task.CompletedTask, default));
        Assert.Equal(0, executor.Calls);
        await Assert.ThrowsAsync<WorkspaceCheckpointException>(() => progress.RunShellBatchAsync(shell, ["npm ci", "npm test"],
            _ => throw new IOException("Snapshot unavailable"), default));
        Assert.Equal(1, executor.Calls);
        using var cancelled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => progress.RunShellBatchAsync(shell, ["npm ci", "npm test"],
            _ => { cancelled.Cancel(); return Task.CompletedTask; }, cancelled.Token));
        Assert.Equal(2, executor.Calls);
    }

    private sealed class BatchExecutor(Func<int, string, int> exit) : Microsoft.Agents.AI.Tools.Shell.ShellExecutor
    {
        internal int Calls;
        public override Task<Microsoft.Agents.AI.Tools.Shell.ShellResult> RunAsync(string command, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Microsoft.Agents.AI.Tools.Shell.ShellResult("output", "", exit(++Calls, command), TimeSpan.Zero, false));
        public override AIFunction AsAIFunction(string name = "run_shell", string? description = null, bool requireApproval = true) => throw new NotSupportedException();
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("npm run verify:visual-loop", true)]
    [InlineData("pnpm run check:types", true)]
    [InlineData("yarn run verify", true)]
    [InlineData("npm ci", true)]
    [InlineData("npm run verify -- --token private-value", false)]
    [InlineData("npm run verify; echo private-value", false)]
    public async Task Workspace_progress_provides_a_digest_and_a_safe_local_script_name(string command, bool visible)
    {
        var reports = new List<JsonElement>();
        var progress = new WorkspaceProgress(Guid.NewGuid(), (value, _) =>
        {
            reports.Add(JsonSerializer.SerializeToElement(value));
            return Task.CompletedTask;
        }, NullLogger.Instance);
        await using var shell = new BoundedWorkspaceShell(new BatchExecutor((_, _) => 0), TimeSpan.FromSeconds(1));
        await progress.RunShellAsync(shell, command, default);

        var started = reports[0];
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(command)));
        Assert.Equal(digest, started.GetProperty("commandDigest").GetString());
        Assert.Equal(visible ? command : null, started.GetProperty("scriptCommand").GetString());
        Assert.DoesNotContain("private-value", JsonSerializer.Serialize(reports));
    }

    [Fact]
    public async Task Policy_denial_is_actionable_tool_data_without_execution_or_validation_receipts()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var reports = new List<JsonElement>();
            var progress = new WorkspaceProgress(Guid.NewGuid(), (value, _) =>
            { reports.Add(JsonSerializer.SerializeToElement(value)); return Task.CompletedTask; }, NullLogger.Instance, workspacePath: root);
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            var preparations = 0;
            shell.BeforeCommand = (_, _) => { preparations++; return Task.CompletedTask; };
            const string command = "cat /sys/class/dmi/id/product_name # private-command-marker";
            var response = await progress.ShellTool(shell).InvokeAsync(new AIFunctionArguments(
                new Dictionary<string, object?> { ["command"] = command }));
            var text = Assert.IsType<JsonElement>(response).GetString();
            Assert.Contains("workspace.command.policy_denied", text);
            Assert.Contains("No process was started", text);
            Assert.Contains("Do not retry", text);
            Assert.Contains("ticket revision", text);
            Assert.DoesNotContain("private-command-marker", text);
            Assert.Equal(0, preparations);
            Assert.Null(shell.Failure);
            Assert.Empty(progress.Validations.Summary(root).Validations);
            Assert.Equal("denied", reports[^1].GetProperty("phase").GetString());
            Assert.Equal(JsonValueKind.Null, reports[^1].GetProperty("exitCode").ValueKind);
            Assert.DoesNotContain("private-command-marker", JsonSerializer.Serialize(reports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Reporting_limit_announces_missing_telemetry_without_stopping_commands()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var reports = new List<JsonElement>();
            var progress = new WorkspaceProgress(Guid.NewGuid(), (value, _) =>
            { reports.Add(JsonSerializer.SerializeToElement(value)); return Task.CompletedTask; }, NullLogger.Instance, operationLimit: 1);
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            for (var i = 0; i < 3; i++) await progress.RunShellAsync(shell, "exit 0", default);
            Assert.Equal(3, reports.Count);
            Assert.Contains("reporting limit reached", reports[^1].GetProperty("message").GetString());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Completed_commands_report_duration_and_output_size_without_the_output()
    {
        var reports = new List<JsonElement>();
        var progress = new WorkspaceProgress(Guid.NewGuid(), (value, _) =>
        { reports.Add(JsonSerializer.SerializeToElement(value)); return Task.CompletedTask; }, NullLogger.Instance);
        await using var shell = new BoundedWorkspaceShell(new BatchExecutor((_, _) => 0), TimeSpan.FromSeconds(1));
        var output = await progress.RunShellAsync(shell, "npm test", default);
        Assert.Equal(2, reports.Count);
        Assert.Equal(JsonValueKind.Null, reports[0].GetProperty("durationMs").ValueKind);
        Assert.True(reports[1].GetProperty("durationMs").GetInt64() >= 0);
        Assert.Equal(output.Length, reports[1].GetProperty("outputCharacters").GetInt32());
        Assert.Matches(@"^Tests succeeded \(exit 0\) in \d+ ms · operation 1;", reports[1].GetProperty("message").GetString());
        Assert.DoesNotContain(output, JsonSerializer.Serialize(reports));
    }

    [Theory]
    [InlineData(0, "0 ms")]
    [InlineData(999, "999 ms")]
    [InlineData(12_345, "12.3 s")]
    [InlineData(125_400, "2 min 5 s")]
    public void Durations_read_naturally(long milliseconds, string expected) =>
        Assert.Equal(expected, WorkspaceProgress.FormatDuration(milliseconds));

    [Fact]
    public void Output_size_counts_what_the_model_receives()
    {
        Assert.Equal(5, WorkspaceProgress.OutputCharacters("hello"));
        Assert.Equal(7, WorkspaceProgress.OutputCharacters(JsonSerializer.SerializeToElement("hello")));
        Assert.Equal(2, WorkspaceProgress.OutputCharacters(new TextContent("hi")));
        Assert.Null(WorkspaceProgress.OutputCharacters(null));
    }

    [Fact]
    public async Task Real_shell_reports_start_exit_and_repetition_without_command_or_output()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var reports = new List<JsonElement>();
            var progress = new WorkspaceProgress(Guid.NewGuid(), (value, _) =>
            { reports.Add(JsonSerializer.SerializeToElement(value)); return Task.CompletedTask; }, NullLogger.Instance);
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            var tool = progress.ShellTool(shell);
            const string commandMarker = "private-command-marker";
            const string outputMarker = "private-output-marker";
            var command = OperatingSystem.IsWindows()
                ? $"Write-Output '{outputMarker}'; exit 1 # {commandMarker}"
                : $"printf '%s\\n' '{outputMarker}'; exit 1 # {commandMarker}";
            var args = new AIFunctionArguments(new Dictionary<string, object?> { ["command"] = command });
            var result = await tool.InvokeAsync(args);
            await tool.InvokeAsync(args);
            Assert.Contains(outputMarker, Assert.IsType<JsonElement>(result).GetString());
            Assert.Equal(4, reports.Count);
            Assert.Equal("started", reports[0].GetProperty("phase").GetString());
            Assert.Equal("failed", reports[1].GetProperty("phase").GetString());
            Assert.Equal(1, reports[1].GetProperty("exitCode").GetInt32());
            Assert.Equal(2, reports[3].GetProperty("repeated").GetInt32());
            // Exit-code status may contain "exit 1" without exposing the executed command.
            var serialized = JsonSerializer.Serialize(reports);
            Assert.DoesNotContain(command, serialized);
            Assert.DoesNotContain(commandMarker, serialized);
            Assert.DoesNotContain(outputMarker, serialized);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Telemetry_failure_does_not_reexecute_tools_and_cancellation_does_not_report_completion()
    {
        var root = Path.Combine(Path.GetTempPath(), "csweet-progress-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var calls = 0;
            var progress = new WorkspaceProgress(Guid.NewGuid(), (_, _) =>
            { calls++; throw new IOException("secret exception must not appear in progress"); }, NullLogger.Instance);
            await using var shell = SoftwareDeveloperHarness.CreateShell(root);
            await progress.RunShellAsync(shell, "exit 0", default);
            Assert.Equal(2, calls);
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => progress.RunShellAsync(shell, "exit 0", cancelled.Token));
            Assert.Equal(2, calls);
        }
        finally { Directory.Delete(root, true); }
    }
}
