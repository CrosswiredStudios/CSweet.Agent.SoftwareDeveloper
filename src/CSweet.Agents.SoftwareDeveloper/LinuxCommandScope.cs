using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;

namespace CSweet.Agents.SoftwareDeveloper;

// The framework still evaluates the original command and owns confinement, environment,
// output bounds and pipe draining. The Linux launcher runs outside the project under
// the same unprivileged account. Isolated Python ignores local modules and site hooks.
internal sealed class LinuxCommandScope(Func<IReadOnlyList<string>?, LocalShellExecutor> create) : ShellExecutor
{
    internal const string Guidance = "Own every browser, server and child process started by a check. " +
        "In try/finally, await browser.close(), close sockets and servers, stop child processes and wait for them to exit. " +
        "Throw on failed assertions and set process.exitCode in the outer catch. Never call process.exit() inside a callback or before cleanup. " +
        "If workspace.command.leftovers is reported, fix the script and rerun the check before submitting evidence. More memory does not repair leaked processes.";

    public override async Task<ShellResult> RunAsync(string command, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var control = Directory.CreateTempSubdirectory("csweet-command-");
        try
        {
            var python = File.Exists("/usr/bin/python3") ? "/usr/bin/python3" : "/usr/bin/python3.12";
            await using var executor = create([python, "-I", "-S", "-c", Supervisor, control.FullName]);
            // Killing the supervisor immediately on cancellation would strand its children.
            // Ask it to stop first. BoundedWorkspaceShell independently caps this cleanup.
            using var registration = token.Register(() =>
                File.Open(Path.Combine(control.FullName, "cancel"), FileMode.CreateNew).Dispose());
            var result = await executor.RunAsync(command, CancellationToken.None);
            var cleaned = File.Exists(Path.Combine(control.FullName, "cleaned"));
            if (!cleaned && !File.Exists(Path.Combine(control.FullName, "done")))
                throw new WorkspaceCommandTerminationException();
            token.ThrowIfCancellationRequested();
            if (!cleaned) return result;
            return WithCleanupFeedback(result);
        }
        finally { control.Delete(recursive: true); }
    }

    internal static ShellResult WithCleanupFeedback(ShellResult result) => new(result.Stdout,
        $"workspace.command.leftovers: The command exited with {result.ExitCode} and left processes running. " +
        "C-Sweet stopped them. This check cannot count as passing. " + Guidance + "\n" + result.Stderr,
        result.ExitCode == 0 ? 125 : result.ExitCode, result.Duration, result.Truncated, result.TimedOut);

    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public override AIFunction AsAIFunction(string name = "run_shell", string? description = null, bool requireApproval = true)
        => throw new NotSupportedException("Use the bounded workspace tool.");

    private const string Supervisor = """
        import ctypes, os, signal, sys, time

        control = sys.argv[1]
        children = '/proc/self/task/%d/children' % os.getpid()
        # A separate subreaper for each invocation owns even grandchildren that call setsid.
        # Never signal a process selected by name, or one outside this command.
        if ctypes.CDLL(None).prctl(36, 1, 0, 0, 0) != 0:  # PR_SET_CHILD_SUBREAPER
            raise RuntimeError('Cannot supervise workspace command')
        with open(children) as f:
            f.read()
        root = os.fork()
        if root == 0:
            os.execv('/bin/bash', ['bash', *sys.argv[2:]])

        status = closing = None
        forced = False
        while True:
            try:
                pid, result = os.waitpid(-1, os.WNOHANG)
            except ChildProcessError:
                break
            if pid == root:
                status = os.waitstatus_to_exitcode(result)
            now = time.monotonic()
            if closing is None:
                if os.path.exists(control + '/cancel'):
                    closing = now
                elif status is not None:
                    closing = now + 0.5  # Allow normal browser helpers to finish.
            if closing is not None and now >= closing:
                if now - closing >= 5:
                    sys.exit(125)  # No completion marker. The host must retire this shell.
                with open(children) as f:
                    direct = f.read().split()
                # Only this single-threaded process reaps these children. PIDs cannot
                # be recycled between this snapshot and kill. Repeat for newly adopted trees.
                for child in direct:
                    try:
                        os.kill(int(child), signal.SIGTERM if now - closing < 0.5 else signal.SIGKILL)
                        forced = True
                    except ProcessLookupError:
                        pass
            if not pid:
                time.sleep(0.02)

        if status is None:
            sys.exit(125)
        with open(control + ('/cleaned' if forced else '/done'), 'x'):
            pass
        sys.exit(status if status >= 0 else 128 - status)
        """;
}
