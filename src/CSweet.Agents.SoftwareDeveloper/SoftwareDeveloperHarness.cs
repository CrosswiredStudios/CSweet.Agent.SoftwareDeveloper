using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

internal static class SoftwareDeveloperHarness
{
    internal const int DefaultContextWindowTokens = 256_000;
    internal const int DefaultOutputTokens = 128_000;
    internal const int MaximumIterationsPerRequest = 48;

    internal static async Task<SoftwareDevelopmentOutcome?> RunImplementationAsync(
        AIAgent harness, AgentSession session, string prompt, string workspacePath, CancellationToken cancellationToken,
        Func<CancellationToken, Task>? checkpoint = null, Func<bool>? shouldPause = null,
        BoundedWorkspaceShell? shell = null, DevelopmentWorkflow? workflow = null, bool verifyOnEntry = true,
        ContextBudget? contextBudget = null, Func<CancellationToken, Task<SoftwareDevelopmentOutcome>>? readOutcome = null)
    {
        var maximumTurns = workflow is null ? DevelopmentWorkflow.BaseTurns : DevelopmentWorkflow.MaximumTurns;
        if (checkpoint is { } save) checkpoint = token => WorkspaceCheckpoint.SaveAsync(save, token);
        using var checkpointCancellation = new ImplementationCancellation(cancellationToken);
        if (workflow is not null)
        {
            workflow.Stop = checkpointCancellation.Stop;
            harness = workflow.Attach(harness);
        }
        if (shell is not null) shell.StopOnFailure = checkpointCancellation.Stop;
        var checkpoints = checkpoint is null ? null : new WorkspaceCheckpoint(checkpoint, checkpointCancellation.Stop);
        if (checkpoints is not null) harness = checkpoints.Attach(harness);
        var assignmentPrompt = prompt;
        var activeSession = session;
        var transportRecoveries = 0;
        var progressRecoveries = 0;
        var contextRecoveries = 0;
        int? reportCorrectionTurn = null;
        // A caller may name the run (a repair); later turns are named by what prompted them.
        var phase = ModelCallPhase.Current ?? ModelCallKinds.Implementation;
        for (var turn = 0; turn < maximumTurns || turn == reportCorrectionTurn; turn++)
        {
            if (workflow is not null)
            {
                if (turn == 0)
                    prompt += "\nExecution checkpoint (context only): " + workflow.ResumeContext;
                else if (reportCorrectionTurn != turn)
                    prompt += "\nCurrent checkpoint. Reuse passing receipts for unchanged source. Address the first missing or failing required check, then write the outcome for independent validation.\n" + workflow.ResumeContext;
                await workflow.BeginTurnAsync(cancellationToken, reportCorrection: turn == reportCorrectionTurn);
                if (workflow.Budget.Extended)
                    prompt += "\nVerified progress earned a bounded continuation. Finish the remaining criterion and report the executed result.";
            }
            AgentResponse response;
            try
            {
                try
                {
                    if (turn == 0 && verifyOnEntry && workflow?.Plan is { } retained && workflow.VerifyPlannedSteps is { } verify &&
                        await verify(retained, false, checkpointCancellation.Token) is { } results)
                        prompt += "\nExisting retained verification executed before further inspection:\n" + results;
                    ModelCallPhase.Set(phase);
                    response = await harness.RunAsync(prompt, activeSession, options: null, checkpointCancellation.Token);
                    if (workflow is not null) await workflow.FinishTurnAsync(response, cancellationToken);
                    if (workflow?.Failure is { } workflowFailure) throw workflowFailure;
                    workflow?.EnsureCompletionReady();
                    if (shell?.ResourceHandoff is { } handoff) throw handoff;
                    if (shell?.Failure is { } shellFailure) throw shellFailure;
                    if (checkpoints?.Failure is { } checkpointFailure) throw checkpointFailure;
                }
                catch (Exception) when (workflow?.Failure is not null)
                {
                    // Only our linked inference token was stopped. Preserve source with the still-authorized
                    // callback token before returning control; a revoked parent never starts another upload.
                    if (checkpoint is not null) await checkpoint(cancellationToken);
                    throw workflow.Failure;
                }
                catch (Exception) when (shell?.ResourceHandoff is not null)
                {
                    throw shell.ResourceHandoff;
                }
                catch (Exception) when (shell?.Failure is not null)
                {
                    // Policy denials start no process. Preserve authored source before escalation.
                    if (shell.Failure is WorkspaceCommandPolicyException && checkpoint is not null)
                        await checkpoint(cancellationToken);
                    // Shutdown is uncertain; a new snapshot could race a surviving command.
                    // Keep the last completed checkpoint and stop all model continuation.
                    throw shell.Failure;
                }
                catch (Exception) when (checkpoints?.Failure is not null)
                {
                    throw checkpoints.Failure;
                }
                catch (Exception error) when (error is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    // A provider/transport failure can occur after file tools have already edited source.
                    // Upload before either starting a fresh session or returning the failure to the host.
                    if (checkpoint is not null) await checkpoint(cancellationToken);
                    throw;
                }
            }
            catch (DevelopmentProgressException) when (workflow is not null && progressRecoveries < 2 && turn < maximumTurns - 1)
            {
                // A controller checkpoint is an internal scheduling event, not a failed ticket attempt.
                // Source was saved above. Keep novelty evidence, discard the expanding transcript,
                // and give the model a bounded fresh session before involving platform retry policy.
                progressRecoveries++;
                workflow.ResumeAfterProgressCheckpoint();
                checkpointCancellation.Reset();
                activeSession = await harness.CreateSessionAsync(cancellationToken);
                phase = ModelCallKinds.ProgressRecovery;
                prompt = "Resume the retained implementation after an automatic progress checkpoint. " +
                    "Do not repeat inspected files or unchanged checks. Complete the next concrete edit/check, or report the actual infrastructure blocker. " +
                    "New relevant inspection and slow inference are permitted; no explicit review-tool call is required.\n" +
                    "\nOriginal assignment:\n" + assignmentPrompt;
                continue;
            }
            catch (Exception error) when (workflow is not null && checkpoint is not null &&
                !cancellationToken.IsCancellationRequested && IncompleteGenerationException.CodeFor(error) is { } code)
            {
                // The inner handler first awaited the source checkpoint. Reserve a single fresh
                // session across repair turns and redeliveries before spending more inference.
                if (shouldPause?.Invoke() == true) return null;
                await workflow.ReserveOutputRecoveryAsync(code,
                    turn < maximumTurns - 1 && !reportCorrectionTurn.HasValue, cancellationToken);
                activeSession = await harness.CreateSessionAsync(cancellationToken);
                phase = ModelCallKinds.OutputRecovery;
                prompt = "The previous generation was incomplete. Resume from the saved workspace with a fresh session. " +
                    "Keep the plan and completed edits. Use a focused line read to confirm missing source. " +
                    "Take one concrete next action, check the result, and finish the required report. " +
                    "Do not assume any action from the interrupted answer ran.\nOriginal assignment:\n" + assignmentPrompt;
                continue;
            }
            catch (Exception error) when (error is not OperationCanceledException &&
                IsContextCapacityFailure(error) && CanRecoverContext(contextRecoveries, contextBudget) && turn < maximumTurns - 1)
            {
                contextRecoveries++;
                // The configured window can exceed the model's real one. Compact against half the budget from now on.
                contextBudget?.Reduce();
                // Source-of-truth state is the retained workspace. Start a clean model session
                // when accumulated messages exceed either the broker or provider context limit.
                activeSession = await harness.CreateSessionAsync(cancellationToken);
                phase = ModelCallKinds.ContextRecovery;
                prompt = "The previous model session exceeded its context capacity. Continue from the files already retained in this workspace. " +
                    "Inspect the current source and .csweet state, implement or repair this ticket, run focused validation, and write .csweet/outcome.json with actual results. " +
                    "Earlier tool output is gone; find what you need with file_access_grep and read only those lines with file_access_read_lines.\n\n" +
                    "Original assignment:\n" + assignmentPrompt;
                continue;
            }
            catch (Exception error) when (error is not OperationCanceledException &&
                IsTransientTransportFailure(error) && transportRecoveries < 2 && turn < maximumTurns - 1)
            {
                // A streamed response can be interrupted after tool output has already changed
                // the retained workspace. Do not fail the work item or replay the old model
                // transcript; resume from the durable files with a bounded, clean session.
                await Task.Delay(TimeSpan.FromSeconds(++transportRecoveries), cancellationToken);
                activeSession = await harness.CreateSessionAsync(cancellationToken);
                phase = ModelCallKinds.TransportRecovery;
                prompt = "The previous model transport was interrupted. Continue from the files already retained in this workspace. " +
                    "Do not redo completed edits or passing checks unless source changed or required runtime dependencies need restoring. Finish the structured outcome promptly when the accepted criteria are satisfied. " +
                    "Do not inspect host paths. You may install project dependencies and portable tools under /run/csweet/workload/tools when runtime internet access is approved. Check a required runtime once with a bounded command, " +
                    "then restore dependencies and run the required validation. If installation is unavailable, record the exact infrastructure blocker and unexecuted checks; do not claim static checks satisfy runtime acceptance. " +
                    "Inspect the current source and .csweet state and write .csweet/outcome.json with only actual results.\n\n" +
                    "Original assignment:\n" + assignmentPrompt;
                continue;
            }
            if (shouldPause?.Invoke() == true)
            {
                if (checkpoint is not null) await checkpoint(cancellationToken);
                return null;
            }
            var approval = response.Messages.SelectMany(x => x.Contents).OfType<ToolApprovalRequestContent>().FirstOrDefault();
            if (approval is not null)
                throw new InvalidOperationException("The implementation paused for a tool approval that cannot be handled in unattended development. No approval was granted.");
            if (File.Exists(Path.Combine(workspacePath, ".csweet", "outcome.json")) || reportCorrectionTurn.HasValue)
            {
                if (readOutcome is null) return null;
                try
                {
                    return await readOutcome(cancellationToken);
                }
                catch (ImplementationOutcomeException error) when (!reportCorrectionTurn.HasValue)
                {
                    reportCorrectionTurn = turn + 1;
                    prompt = error.CorrectionPrompt;
                    continue;
                }
            }
            if (checkpoint is not null) await checkpoint(cancellationToken);
            var lastAssistant = response.Messages.LastOrDefault(x => x.Role == ChatRole.Assistant);
            if (lastAssistant is not null &&
                !lastAssistant.Contents.OfType<FunctionCallContent>().Any() &&
                !lastAssistant.Contents.OfType<TextContent>().Any(x => !string.IsNullOrWhiteSpace(x.Text)))
            {
                var reasoning = string.Concat(lastAssistant.Contents.OfType<TextReasoningContent>().Select(x => x.Text));
                if (reasoning.Contains("<tool_call|>", StringComparison.Ordinal) ||
                    reasoning.Contains("<|tool_call>", StringComparison.Ordinal) ||
                    reasoning.Contains("<tool_call>", StringComparison.Ordinal))
                    throw new ModelToolProtocolException();
            }
            var finalizationTurn = workflow is null ? turn == maximumTurns - 2 :
                workflow.Budget.Turns >= DevelopmentWorkflow.BaseTurns - 1;
            phase = finalizationTurn ? ModelCallKinds.Finalization : ModelCallKinds.Continuation;
            prompt = finalizationTurn
                ? "Finalization is required now. Inspect the current workspace, run the focused validation needed for this ticket, and write .csweet/outcome.json with the actual results. Do not stop after describing the next step."
                : "The implementation is not complete: .csweet/outcome.json is missing. Continue in this same workspace and session. " +
                  "Use the workspace tools to implement the requested files, run relevant tests, and write the required outcome with actual validation results. " +
                  "A plan or promise is not completion. If a necessary tool or dependency is unavailable, explain the precise blocker.";
        }
        if (workflow is not null) throw new DevelopmentBudgetException(workflow.Budget, workflow.Plan);
        throw new InvalidOperationException("The coding agent stopped without a structured implementation outcome after six bounded continuation attempts. Source files remain in the workspace; deployment has not started.");
    }

    private sealed class ImplementationCancellation(CancellationToken parent) : IDisposable
    {
        private CancellationTokenSource _current = CancellationTokenSource.CreateLinkedTokenSource(parent);
        internal CancellationToken Token => _current.Token;
        internal void Stop() { try { _ = _current.CancelAsync(); } catch (ObjectDisposedException) { } }
        internal void Reset() { _current.Dispose(); _current = CancellationTokenSource.CreateLinkedTokenSource(parent); }
        public void Dispose() => _current.Dispose();
    }

    /// <summary>A run recovers from a context overflow once, or twice when it has a budget to halve.</summary>
    internal const int MaximumContextRecoveries = 2;

    internal static bool CanRecoverContext(int recoveries, ContextBudget? budget) =>
        recoveries == 0 || budget is not null && recoveries < MaximumContextRecoveries && budget.CanReduce;

    internal static bool IsContextCapacityFailure(Exception error)
    {
        if (error is WorkspaceCheckpointException) return false;
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is CSweet.Agent.SDK.PlatformCapabilityException { FailureCode: "llm.context_length" } ||
                current.Message.Contains("exceeds the message, text, or tool limit", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("exceeds the model's context capacity", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("context length", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("context window", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static bool IsTransientTransportFailure(Exception error)
    {
        return !IsContextCapacityFailure(error) && DevelopmentTransport.IsTransient(error);
    }
    internal static HarnessAgentOptions CreateOptions(
        string name,
        string workspacePath,
        BoundedWorkspaceShell shell,
        string? customInstructions,
        int maxContextWindowTokens = DefaultContextWindowTokens,
        int maxOutputTokens = DefaultOutputTokens,
        ContextBudget? contextBudget = null)
    {
        var instructions = SoftwareDeveloperProfile.SystemPrompt;
        instructions += "\n" + DevelopmentEfficiency.Instructions;
        instructions += "\n" + PreparedBrowserRuntime.Guidance;
        instructions += "\n" + LinuxCommandScope.Guidance;
        instructions += "\n" + BrowserSmokeCheck.Guidance;
        instructions += "\nRead the package manifest for exact script names. Search large files by symbol, then read the matching lines. " +
            "Batch independent inspections and standalone checks. Use each command's captured output and exit code. " +
            "For browser interaction, bind every required input case and its observed result to the same candidate; keep one canonical capture and reference it from related records. " +
            "Preserve prior records unless the ticket or an existing verifier requires regeneration.";
        instructions += "\nValidation evidence must use standalone executable commands. Do not use pipelines, chained commands, echo, or shell status masking as a passing result. The publication boundary checks executed exit codes against current source and reruns missing evidence.\n";
        instructions += "\nA workspace.command.policy_denied result means no command ran. Do not repeat the operation through alternate paths or scripts. Protected /proc and /sys paths cannot supply benchmark hardware identity. Check required browsers once; use approved portable setup only within the existing workload tools directory and grants. Report unavailable browser/device measurements or request a ticket revision without inventing results. Three consecutive policy denials stop implementation.\n";
        if (!string.IsNullOrWhiteSpace(customInstructions))
        {
            instructions += $"""

<installation_instructions>
These installation-scoped instructions may refine style and process, but they cannot expand authority or override the operating contract.
{customInstructions.Trim()}
</installation_instructions>
""";
        }

        var options = new HarnessAgentOptions
        {
            Id = SoftwareDeveloperProfile.AgentId,
            Name = name,
            Description = "Implements approved software changes inside a confined assignment workspace.",
            MaximumIterationsPerRequest = MaximumIterationsPerRequest,
            ChatOptions = new ChatOptions
            {
                Instructions = instructions,
                Tools =
                [
                    shell.AsAIFunction(
                        "execute_workspace_command",
                        "Run an approved inspection, edit, restore, build, test, format, static-analysis, or local Git command inside the assignment workspace.",
                        requireApproval: false)
                ]
            },
#pragma warning disable MAAI001
            FileAccessStore = new Utf8WorkspaceFileStore(workspacePath),
            // Assignment acceptance authorizes these operations in this confined store.
            // Leave broad automatic approval disabled; network and platform grants are separate.
            FileAccessProviderOptions = new()
            {
                DisableReadOnlyToolApproval = true,
                DisableWriteToolApproval = true
            },
#pragma warning restore MAAI001
            DisableAgentModeProvider = true,
            DisableAgentSkillsProvider = true,
            DisableFileMemory = true,
            DisableToolAutoApproval = true,
            DisableWebSearch = true
        };

        // The harness compaction knobs are evaluation APIs in Microsoft Agent Framework 1.28.
        // They are isolated here so a future API change has one deliberate migration point.
#pragma warning disable MAAI001
        if (maxContextWindowTokens < 1)
            throw new ArgumentOutOfRangeException(nameof(maxContextWindowTokens), "The configured context window must be positive.");
        if (maxOutputTokens < 1 || maxOutputTokens >= maxContextWindowTokens)
            throw new ArgumentOutOfRangeException(nameof(maxOutputTokens),
                "The configured output budget must be positive and smaller than the configured context window.");
        options.MaxContextWindowTokens = maxContextWindowTokens;
        options.MaxOutputTokens = maxOutputTokens;
        options.CompactionStrategy = DevelopmentEfficiency.ToolHistory(
            contextBudget ?? new ContextBudget(maxContextWindowTokens - maxOutputTokens));
#pragma warning restore MAAI001
        return options;
    }

    internal static BoundedWorkspaceShell CreateShell(string workspacePath, TimeSpan? commandTimeout = null)
    {
        var environment = new Dictionary<string, string?>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            [OperatingSystem.IsWindows() ? "Path" : "PATH"] = "/run/csweet/workload/tools/bin" + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            ["PATHEXT"] = OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD" : null,
            ["HOME"] = "/run/csweet/workload/home",
            ["npm_config_cache"] = "/run/csweet/workload/cache/npm",
            ["PIP_CACHE_DIR"] = "/run/csweet/workload/cache/pip",
            ["CSWEET_RUNTIME_NETWORK_MODE"] = Environment.GetEnvironmentVariable("CSWEET_RUNTIME_NETWORK_MODE"),
            ["CSWEET_WORKLOAD_TOOLS"] = "/run/csweet/workload/tools",
            ["DOTNET_CLI_HOME"] = "/run/csweet/workload/home/dotnet",
            ["NUGET_PACKAGES"] = "/run/csweet/workload/cache/nuget",
            ["HTTP_PROXY"] = Environment.GetEnvironmentVariable("HTTP_PROXY"),
            ["HTTPS_PROXY"] = Environment.GetEnvironmentVariable("HTTPS_PROXY"),
            ["ALL_PROXY"] = Environment.GetEnvironmentVariable("ALL_PROXY"),
            ["NO_PROXY"] = Environment.GetEnvironmentVariable("NO_PROXY"),
            // Build servers intentionally outlive their parent, which is incompatible
            // with command-scoped cleanup. Use one-shot compilers in the Linux guest.
            ["MSBUILDDISABLENODEREUSE"] = OperatingSystem.IsLinux() ? "1" : null,
            ["DOTNET_CLI_USE_MSBUILD_SERVER"] = OperatingSystem.IsLinux() ? "0" : null,
            ["UseSharedCompilation"] = OperatingSystem.IsLinux() ? "false" : null,
            ["CI"] = "true"
        };
        PreparedBrowserRuntime.Configure(environment);
        var timeout = commandTimeout ?? BoundedWorkspaceShell.CommandTimeout;
        var policy = CreateShellPolicy();
        LocalShellExecutor CreateExecutor(IReadOnlyList<string>? argv) => new(new LocalShellExecutorOptions
        {
            // Confined commands already re-anchor at the workspace. Do not share shell
            // stdin, jobs, or option state between independent validation commands.
            Mode = ShellMode.Stateless,
            WorkingDirectory = workspacePath,
            ConfineWorkingDirectory = true,
            CleanEnvironment = true,
            Environment = environment,
            ShellArgv = argv,
            Timeout = argv is null ? timeout : timeout + TimeSpan.FromSeconds(8),
            MaxOutputBytes = 32 * 1024,
            AcknowledgeUnsafe = true,
            Policy = policy
        });
        DirectoryInfo? temporaryHome = null;
        try
        {
            // Standalone Linux runners do not mount the certified workload home. Full Chrome
            // needs a writable configuration directory even with a private --user-data-dir.
            if (OperatingSystem.IsLinux() && !Directory.Exists(environment["HOME"]))
            {
                temporaryHome = Directory.CreateTempSubdirectory("csweet-shell-home-");
                environment["HOME"] = temporaryHome.FullName;
                environment["DOTNET_CLI_HOME"] = Path.Combine(temporaryHome.FullName, "dotnet");
            }
            ShellExecutor executor = OperatingSystem.IsLinux() ? new LinuxCommandScope(CreateExecutor) : CreateExecutor(null);
            return new BoundedWorkspaceShell(executor, timeout, policy: policy,
                workingDirectory: workspacePath, temporaryHome: temporaryHome);
        }
        catch
        {
            temporaryHome?.Delete(recursive: true);
            throw;
        }
    }

    internal static ShellPolicy CreateShellPolicy() => new ShellPolicy(
                denyList:
                [
                    @"(^|[;&|]\s*)(sudo|su|doas|mount|umount|nsenter)\b",
                    @"(^|[;&|]\s*)(docker|podman|kubectl|crictl)\b",
                    @"(^|[;&|]\s*)(ps|top|htop|pstree|lsof)\b",
                    @"(^|[\s""'])(/proc|/sys|/dev|/run/secrets)(/|[\s""']|$)",
                    @"(^|[;&|]\s*)(env|printenv|set)\s*($|[;&|])",
                    @"\bgit\s+(push|remote\s+(remove|rename|set-url)|rebase|reset\s+--hard|filter-branch)\b",
                    @"\bgit\b.*\s(--force|-f|--delete)\b",
                    @"(^|[;&|]\s*)(shutdown|reboot|kill|pkill|killall)\b",
                    @"(^|[;&|]\s*)chown\s+.*(/|\\)(etc|run|proc|sys|dev)\b",
                    @"(^|[;&|]\s*)chmod\s+.*(/|\\)(etc|proc|sys|dev)\b",
                    @"(^|[;&|]\s*)chmod\s+.*(/|\\)run(?!/csweet/workload/tools(?:/|[\s""']|$))\b",
                    @"(^|[;&|]\s*)chmod\s+.*\.\.(?:/|\\)"
                ],
                allowList: null,
                custom: null);

}
