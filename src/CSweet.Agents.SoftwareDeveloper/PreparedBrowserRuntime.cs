namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Discover the browser already provisioned in the certified development image, without downloads.</summary>
internal sealed record PreparedBrowserRuntime(string CachePath, string Executable)
{
    internal const string ImageRoot = "/usr/lib/csweet/toolchains/node-typescript";
    private static readonly Lazy<PreparedBrowserRuntime?> Prepared = new(() => Discover(ImageRoot));

    // A blank-page dump tests browser startup only. Chromium's dump mode can hang
    // even after the assigned worker's bounded startup probe has already succeeded.
    internal static bool IsBlankPageDump(string command)
    {
        var args = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (args.Length < 3 || !args.Contains("--dump-dom", StringComparer.Ordinal) ||
            !args.Any(arg => arg.Trim('"', '\'') == "about:blank") ||
            !args.Skip(1).All(IsStartupArgument))
            return false;
        var executable = args[0].Trim('"', '\'').Replace('\\', '/').Split('/')[^1];
        return executable is "chrome" or "chrome.exe" or "chromium" or "chromium-browser" or
            "google-chrome" or "chrome-headless-shell" or "$CHROMIUM_PATH" or "$CHROME_BIN";
    }

    private static bool IsStartupArgument(string argument) => argument.Trim('"', '\'') is
        "about:blank" or "--remote-debugging-port=0" or "--dump-dom" or "--headless" or "--headless=new" or "--no-sandbox" or
        "--disable-dev-shm-usage" or "--disable-gpu" or "--no-first-run" ||
        argument.StartsWith("--user-data-dir=", StringComparison.Ordinal);

    internal static void Configure(IDictionary<string, string?> environment)
    {
        if (SelectedExecutable() is not { } path) return;
        environment["CHROMIUM_PATH"] = environment["CHROME_BIN"] = path;
        if (Prepared.Value is { } image) environment["PLAYWRIGHT_BROWSERS_PATH"] = image.CachePath;
    }

    private static string? SelectedExecutable()
    {
        foreach (var key in new[] { "CHROMIUM_PATH", "CHROME_BIN" })
            if (Environment.GetEnvironmentVariable(key) is { } path && Path.IsPathFullyQualified(path) && File.Exists(path))
                return path;
        return Prepared.Value?.Executable;
    }

    internal static string Guidance => SelectedExecutable() is { } executable
        ? $"The assigned worker provides Chromium at {executable}. Use the executable exported in CHROMIUM_PATH and CHROME_BIN for browser checks."
        : "Check the assigned worker browser probe or the explicit CHROMIUM_PATH/CHROME_BIN before assuming Chromium is missing. Check approved workload tools once; if unavailable after one permitted setup attempt, retain the exact infrastructure gap. Never claim a skipped browser check passed.";

    internal static PreparedBrowserRuntime? Discover(string imageRoot)
    {
        try
        {
            var cache = Path.Combine(imageRoot, "browsers");
            var metadata = Path.Combine(imageRoot, "versions.json");
            if (!Directory.Exists(imageRoot) || !File.Exists(metadata) || !Directory.Exists(cache) ||
                Linked(imageRoot) || Linked(metadata) || Linked(cache)) return null;
            foreach (var revision in Directory.EnumerateDirectories(cache).Order(StringComparer.Ordinal).Take(32))
            {
                if (Linked(revision)) continue;
                foreach (var relative in new[] { "chrome-headless-shell-linux64/chrome-headless-shell", "chrome-linux/headless_shell",
                    "chrome-linux64/chrome", "chrome-linux/chrome" })
                {
                    var executable = Path.Combine(revision, relative.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(executable) && !Linked(Path.GetDirectoryName(executable)!) && !Linked(executable))
                        return new(cache, executable);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private static bool Linked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
