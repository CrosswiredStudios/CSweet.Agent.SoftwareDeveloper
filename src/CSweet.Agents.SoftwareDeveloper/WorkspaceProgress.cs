using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Reports executed local tools without copying commands, file content, or output into progress.</summary>
internal sealed class WorkspaceProgress(Guid itemId, Func<object, CancellationToken, Task> report, ILogger logger,
    int operationLimit = 500, string? workspacePath = null)
{
    internal WorkspaceValidation Validations { get; } = new();
    internal WorkspaceTimeoutRepair? TimeoutRepair { get; set; }
    internal AIFunction TimeoutRecheckTool(BoundedWorkspaceShell shell, WorkspaceTimeoutRepair repair) =>
        AIFunctionFactory.Create(async (string observedEnvironmentChange, CancellationToken cancellationToken) =>
            string.IsNullOrWhiteSpace(observedEnvironmentChange)
                ? "Describe the observed environment change before explicitly rerunning the timed-out command."
                : (await RunShellCoreAsync(shell, repair.Command, cancellationToken, diagnosed: true)).Output,
            "recheck_after_timeout", "Rerun the interrupted command after diagnosing and correcting an external cause without changing source.");
    internal string? BrowserRuntimeProbe { get; set; }
    private readonly SemaphoreSlim _reports = new(1, 1);
    private readonly object _sync = new();
    private int _operations;
    private int _fileUpdates;
    private string? _lastCommand;
    private int _repetitions;

    internal AIAgent Attach(AIAgent agent) => agent.AsBuilder().Use(InvokeAsync).Build();

    private async ValueTask<object?> InvokeAsync(AIAgent agent, FunctionInvocationContext context,
        Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> next, CancellationToken token)
    {
        var label = context.Function.Name switch
        {
            "file_access_read" => "Read file", "file_access_read_lines" => "Read file lines", "file_access_ls" => "List files", "file_access_grep" => "Search files",
            "file_access_write" => "Write file", "file_access_replace" or "file_access_replace_lines" => "Update file",
            "file_access_delete" => "Delete file", _ => null
        };
        if (label is null) return await next(context, token);
        var operation = Interlocked.Increment(ref _operations);
        await PublishAsync(operation, label, "started", null, 1, token);
        var started = Stopwatch.GetTimestamp();
        object? result;
        try { result = await next(context, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch
        {
            await PublishAsync(operation, label, "failed", null, 1, token, durationMs: ElapsedMilliseconds(started));
            throw;
        }
        // File tools may return a diagnostic instead of throwing. A returned result is not a validation pass.
        if (label is "Write file" or "Update file" or "Delete file")
            Interlocked.Increment(ref _fileUpdates);
        await PublishAsync(operation, label, "returned", null, 1, token,
            durationMs: ElapsedMilliseconds(started), outputCharacters: OutputCharacters(result));
        return result;
    }

    internal AIFunction ShellTool(BoundedWorkspaceShell shell) => AIFunctionFactory.Create(
        (string command, CancellationToken cancellationToken) => RunShellAsync(shell, command, cancellationToken),
        "execute_workspace_command",
        "Run an approved inspection, edit, restore, build, test, format, static-analysis, or local Git command inside the assignment workspace.");

    internal AIFunction ShellBatchTool(BoundedWorkspaceShell shell, Func<CancellationToken, Task> checkpoint) => AIFunctionFactory.Create(
        (string[] commands, CancellationToken cancellationToken) => RunShellBatchAsync(shell, commands, checkpoint, cancellationToken),
        "execute_workspace_commands",
        "Run up to eight ordered standalone workspace commands in one call. Each has its own exit code, validation receipt and source checkpoint. Stops at the first failure or denial; no commands are replayed automatically.");

    internal async Task<string> RunShellBatchAsync(BoundedWorkspaceShell shell, string[] commands,
        Func<CancellationToken, Task> checkpoint, CancellationToken token)
    {
        if (commands.Length is < 1 or > 8 || commands.Any(command => !WorkspaceValidation.IsStandalone(command)))
            return "No commands ran. Supply one to eight standalone executable commands without pipelines or chaining.";
        var output = new StringBuilder();
        for (var index = 0; index < commands.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var result = await RunShellCoreAsync(shell, commands[index], token);
            // Persist after each actual command, before the next command or inference can start.
            await WorkspaceCheckpoint.SaveAsync(checkpoint, token);
            output.AppendLine($"Command {index + 1}: {commands[index]}").AppendLine(result.Output);
            if (!result.Succeeded)
            {
                output.AppendLine($"Batch stopped; {commands.Length - index - 1} later commands did not run.");
                break;
            }
        }
        return output.ToString();
    }

    private readonly SourceInspection? inspection = workspacePath is null ? null : new(workspacePath);
    private readonly Dictionary<string, (string Source, string Output)> lookups = new(StringComparer.Ordinal);

    internal async Task<string> RunShellAsync(BoundedWorkspaceShell shell, string command, CancellationToken token)
    {
        var source = inspection is null ? null : await inspection.ReadLookupAsync(command, token);
        if (source is not null)
            lock (_sync)
                if (lookups.TryGetValue(command, out var cached) && cached.Source == source.Digest)
                    return "Reused this lookup on unchanged source. Use search_source_context to get several symbols and adjacent lines together.\n" + cached.Output;
        var result = await RunShellCoreAsync(shell, command, token);
        if (source is null || !result.Succeeded || result.Output.Length > 8192 ||
            (await inspection!.ReadLookupAsync(command, token))?.Digest != source.Digest) return result.Output;
        var output = result.Output;
        if (source.Term.Length > 0)
            output += "\nSource context:\n" + SourceInspection.Context(source.Text, [source.Term], 1, token);
        lock (_sync)
        {
            if (lookups.Count >= 12 && !lookups.ContainsKey(command)) lookups.Remove(lookups.Keys.First());
            lookups[command] = (source.Digest, output);
        }
        return output;
    }

    internal async Task<(string Output, bool Succeeded, int ExitCode)> RunShellCoreAsync(BoundedWorkspaceShell shell, string command, CancellationToken token, bool diagnosed = false)
    {
        token.ThrowIfCancellationRequested();
        if (!diagnosed && TimeoutRepair is { } repair && command.Trim() == repair.Command &&
            workspacePath is not null && WorkspaceValidation.SourceFingerprint(workspacePath) == repair.Source)
            return ("Deferred on unchanged source. No command ran and no validation receipt was recorded. " + repair.Guidance, false, -1);
        if (!diagnosed && workspacePath is not null && Validations.HasRestoredCheck(command, workspacePath))
            return ("Reused the passing checkpoint for this command on unchanged source and inputs (exit 0). No new execution.", true, 0);
        var operation = Interlocked.Increment(ref _operations);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command)));
        int repeated;
        lock (_sync)
        {
            _repetitions = digest == _lastCommand ? _repetitions + 1 : 1;
            _lastCommand = digest;
            repeated = _repetitions;
        }
        if (PreparedBrowserRuntime.IsBlankPageDump(command))
        {
            await PublishAsync(operation, "Chromium blank-page DOM dump", "skipped", null, repeated, token, digest);
            var diagnostic = BrowserRuntimeProbe is { Length: > 0 } probe
                ? "Assigned worker startup probe: " + probe
                : "Browser startup has not been verified for this assignment.";
            return ($"Skipped the blank-page DOM dump. {diagnostic}\nUse check_browser_build on the project's static directory. No project validation ran for this command.", false, -1);
        }
        var label = command.Trim() switch
        {
            "npm run typecheck" => "Typecheck", "npm run lint" => "Lint", "npm run build" => "Build",
            "npm test" or "npm run test" => "Tests", "npm ci" => "Install dependencies",
            "npm run ci" => "Validation", _ => "Workspace command"
        };
        // Only simple local script invocations can appear in recovery feedback. Other arguments
        // (environment values, URLs and inline code in particular) stay out of ticket comments.
        var publicCommand = SafeScriptCommand(command) ? command : null;
        await PublishAsync(operation, label, "started", null, repeated, token, digest, publicCommand);
        ShellResult result;
        var source = workspacePath is null ? null : WorkspaceValidation.SourceFingerprint(workspacePath);
        var started = Stopwatch.GetTimestamp();
        try { result = await shell.RunAsync(command, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (WorkspaceCommandPolicyException error) when (!error.RecoveryExhausted)
        {
            await PublishAsync(operation, label, "denied", null, repeated, token, durationMs: ElapsedMilliseconds(started));
            // An expected denial is model-visible data, not an opaque function exception.
            // No process ran, so do not manufacture an exit code or validation receipt.
            return (error.Message, false, -1);
        }
        catch
        {
            await PublishAsync(operation, label, "failed", null, repeated, token, durationMs: ElapsedMilliseconds(started));
            throw;
        }
        var duration = ElapsedMilliseconds(started);
        var formatted = SourceInspection.FormatForModel(command, result, token);
        await PublishAsync(operation, label, result.TimedOut ? "timed out" : result.ExitCode == 0 ? "succeeded" : "failed",
            result.ExitCode, repeated, token, durationMs: duration, outputCharacters: formatted.Length);
        if (source is not null) Validations.Record(command, result, source);
        return (formatted, !result.TimedOut && result.ExitCode == 0, result.ExitCode);
    }

    internal static bool SafeScriptCommand(string command) => command.Length <= 180 &&
        System.Text.RegularExpressions.Regex.IsMatch(command,
            @"\A(?:(?:npm|pnpm|yarn) run [A-Za-z0-9][A-Za-z0-9:_-]*|npm ci|(?:npm|pnpm|yarn) test|(?:node|python3?|bash) (?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.(?:mjs|cjs|js|py|sh)(?: (?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.(?:json|html|md))?)\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static long ElapsedMilliseconds(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    /// <summary>Size of what the model receives from a tool, as a count only; the content is never reported.</summary>
    internal static int? OutputCharacters(object? result) => result switch
    {
        string text => text.Length,
        TextContent content => content.Text?.Length ?? 0,
        System.Text.Json.JsonElement element => element.GetRawText().Length,
        _ => null
    };

    internal static string FormatDuration(long milliseconds) => milliseconds switch
    {
        < 1_000 => $"{milliseconds} ms",
        < 60_000 => $"{milliseconds / 1_000.0:0.0} s",
        _ => $"{milliseconds / 60_000} min {milliseconds % 60_000 / 1_000} s"
    };

    private async Task PublishAsync(int operation, string label, string phase, int? exitCode, int repeated, CancellationToken token,
        string? commandDigest = null, string? scriptCommand = null, long? durationMs = null, int? outputCharacters = null)
    {
        token.ThrowIfCancellationRequested();
        // Reserve room for SDK/model progress in the bounded inbox. One explicit notice replaces
        // later local telemetry; reaching the reporting limit never interrupts the actual tool.
        var limit = Math.Clamp(operationLimit, 1, 500);
        if (operation > limit && (operation != limit + 1 || phase != "started")) return;
        await _reports.WaitAsync(token);
        try
        {
            var message = $"{label} {phase}" + (exitCode is { } code ? $" (exit {code})" : "") +
                (durationMs is { } elapsed ? $" in {FormatDuration(elapsed)}" : "") +
                $" · operation {operation}; {Volatile.Read(ref _fileUpdates)} file update attempts returned." +
                (repeated > 1 ? $" Same command run {repeated} times consecutively." : "");
            if (operation > limit) message = "Workspace progress reporting limit reached; later local operations are not shown. Work continues.";
            await report(new { itemId, kind = "workspace-tool", message, operation, phase, exitCode, repeated, commandDigest, scriptCommand,
                durationMs, outputCharacters }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Losing telemetry must not cause a completed mutation to be repeated. Do not log payloads or exceptions.
            logger.LogWarning("Workspace progress could not be reported; local work is continuing.");
        }
        finally { _reports.Release(); }
    }
}
