using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Feature-owned expectations. The SDK owns the capture, including pass/fail evaluation.</summary>
internal sealed class BrowserFeatureIndex
{
    internal const string Guidance = """
        Keep registration, checks and event expectations in the feature module. Use a stable registry and
        one SDK capture per build. Avoid a central list of IDs, fixed total check counts, per-feature copies
        of the full report and hand-edited snapshots. For extensible records add one tests/browser-scenarios/*.json
        per feature, e.g. {"build":"site","record":"observations.md","id":"checkout","checks":["total matches"],"events":["total"]}.
        The feature build may name the static-site output ID or its directory. Use the physical output path
        for browser commands and reports. Use exact required check names and event types. The agent discovers these files
        at submission, matches them against the fresh SDK capture and reports each scenario separately. Additions
        must preserve all earlier checks. Where existing scripts hardcode scenario totals, migrate their expectations
        to feature declarations and generic read-only checks, preserving negative controls and custom assertions.
        """;

    private sealed record Contract(string Build, string Record, string Id, string[] Checks, string[] Events);
    private readonly List<Contract> contracts = [];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    internal bool UsesOutputId { get; private set; }

    internal static BrowserFeatureIndex Read(string root, BrowserOutput? output = null)
    {
        var index = new BrowserFeatureIndex();
        var directory = root;
        foreach (var part in new[] { "tests", "browser-scenarios" })
        {
            directory = Path.Combine(directory, part);
            if (!Directory.Exists(directory)) return index;
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Browser scenario declarations cannot use linked directories.");
        }
        var files = Directory.EnumerateFiles(directory, "*.json").Take(129).ToArray();
        if (files.Length > 128) throw new ArgumentException("Too many browser scenario declarations.");
        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            var info = new FileInfo(file);
            var error = $"Invalid or duplicate feature declaration in tests/browser-scenarios/{info.Name}.";
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > 32768) throw new ArgumentException(error);
            Contract? entry;
            try { entry = JsonSerializer.Deserialize<Contract>(File.ReadAllText(file), Json); }
            catch (JsonException) { throw new ArgumentException(error); }
            if (entry is not { Id.Length: > 0 and <= 128, Record.Length: > 0, Build.Length: > 0 } ||
                string.IsNullOrWhiteSpace(entry.Id) || entry.Id.Any(char.IsControl) || !Names(entry.Checks) || !Names(entry.Events) ||
                !Canonical(entry.Record) || entry.Build != "." && !Canonical(entry.Build) ||
                !entry.Record.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(error);
            var build = (output ??= new BrowserOutput(root)).Resolve(entry.Build);
            index.UsesOutputId |= build != entry.Build;
            entry = entry with { Build = build };
            if (index.contracts.Any(c => BrowserRecordBindings.Paths.Equals(entry.Build, c.Build) && c.Id == entry.Id))
                throw new ArgumentException(error);
            BrowserScenarios.Command(entry.Build, [entry.Record]);
            index.contracts.Add(entry);
        }
        return index;

        static bool Canonical(string path) => !path.Contains('\\') && path.Split('/').All(s => s is not ("" or "." or ".."));
        static bool Names(string[]? items) => items is { Length: > 0 and <= 256 } &&
            items.All(s => !string.IsNullOrWhiteSpace(s)) && items.Distinct(StringComparer.Ordinal).Count() == items.Length;
    }

    internal void Register(Action<string, IEnumerable<string>> add)
    {
        foreach (var contract in contracts) add(contract.Build, [contract.Record]);
    }

    // Match by target + exact scenario name, never by index or by the cardinality of another feature's data.
    internal IReadOnlyList<string> Verify(string root, string target, IEnumerable<string> records)
    {
        var entries = contracts.Where(c => BrowserRecordBindings.Paths.Equals(c.Build, target)).ToArray();
        if (entries.Length == 0) return [];
        var captures = BrowserScenarios.ActiveRecords(root).ToDictionary(x => x.Path, x => x.Capture, BrowserRecordBindings.Paths);
        List<string> results = [];
        foreach (var entry in entries.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            if (!records.Contains(entry.Record, BrowserRecordBindings.Paths) ||
                !captures.TryGetValue(entry.Record, out var capture) ||
                capture is not { Contract: 1, Passed: true, Valid: true, Scenarios: not null, Build.Length: 64 } ||
                !capture.Build.All(Uri.IsHexDigit))
                throw new ArgumentException($"Expected an active passing record for {target}/{entry.Id} in {entry.Record}.");
            var matches = capture.Scenarios.Where(s => s?.Id == entry.Id).ToArray();
            if (matches.Length != 1 || matches[0] is not { Passed: true, Checks: not null, Events: not null } scenario ||
                scenario.Checks.Any(c => c is not { Passed: true }) ||
                entry.Checks.Any(name => scenario.Checks.Count(c => c.Name == name) != 1) ||
                entry.Events.Any(type => !scenario.Events.Any(e => e?.Type == type)))
                throw new ArgumentException($"Missing, duplicate or failing scenario, check or event for {target}/{entry.Id} in {entry.Record}.");
            results.Add($"{entry.Id} ({scenario.Checks.Count} checks, {scenario.Events.Count} events)");
        }
        return results;
    }
}
