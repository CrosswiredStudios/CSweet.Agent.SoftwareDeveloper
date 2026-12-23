using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Resolve each active observation to one entry point before any runner writes a file.</summary>
internal sealed class BrowserRecordBindings(string root)
{
    internal const string RepairDirection = "Repair browser record targets from the retained assignment";
    internal static StringComparer Paths => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, string> published = new(Paths);

    // A failed checkpoint can already contain a perfectly formed receipt for the WRONG target.
    // The last accepted publication on this exact base is independent of the damaged file.
    internal void Remember(DevelopmentStageOutput? publication, Guid repository, string commit)
    {
        if (publication is null || publication.RepositoryId != repository || repository == Guid.Empty ||
            !string.Equals(publication.CommitSha, commit, StringComparison.OrdinalIgnoreCase) ||
            publication.ResubmitsIntegratedCandidate || string.IsNullOrWhiteSpace(commit)) return;
        foreach (var receipt in publication.Validations ?? [])
        {
            if (receipt is null || !WorkItemVerifications.IsBrowserScenariosReceipt(receipt.Command, receipt.Succeeded, receipt.ExitCode)) continue;
            var directory = Target(receipt.Command);
            foreach (var path in WorkItemVerifications.ScenarioRecords(receipt.Command))
                Claim(published, path, directory);
        }
    }

    internal Dictionary<string, HashSet<string>> Resolve(Dictionary<string, HashSet<string>> requested,
        string? primary = null, IEnumerable<string>? listed = null)
    {
        var targets = new Dictionary<string, HashSet<string>>(Paths);
        var owners = new Dictionary<string, string>(Paths);
        foreach (var (directory, paths) in requested)
        {
            var target = Relative(directory);
            if (!targets.ContainsKey(target)) targets.Add(target, new(Paths));
            foreach (var path in paths) Claim(owners, path, target);
        }
        if (primary is not null)
        {
            // The report's flat list cannot express multiple entry points. Retain known
            // bindings and use the primary directory only for genuinely new records.
            var target = Relative(primary);
            targets.TryAdd(target, new(Paths));
            foreach (var path in listed ?? []) Claim(owners, path, Owner(Relative(path)) ?? target);
        }
        if (targets.Count == 0) return targets;
        var unscoped = new List<string>();
        foreach (var (path, _) in BrowserScenarios.ActiveRecords(root))
        {
            var known = Owner(path);
            if (known is not null)
            {
                if (owners.TryGetValue(path, out var declared) && !Paths.Equals(declared, known)) throw Conflict(path, known);
                owners[path] = known;
            }
            else if (!owners.ContainsKey(path)) unscoped.Add(path);
        }
        foreach (var (path, target) in owners)
        {
            if (!targets.TryGetValue(target, out var records)) targets.Add(target, records = new(Paths));
            records.Add(path);
        }
        foreach (var path in unscoped)
        {
            if (targets.Count != 1) throw Conflict(path);
            targets.Single().Value.Add(path);
        }
        // A bad path, archived file or conflicting declaration must stop the whole
        // batch before any of its targets can write.
        foreach (var (target, paths) in targets)
        {
            BrowserScenarios.Command(target, paths);
            CheckWrite(target, paths);
        }
        return targets;
    }

    internal void CheckWrite(string directory, IEnumerable<string> records)
    {
        var requested = Relative(directory);
        foreach (var record in records)
        {
            var path = Relative(record);
            if (Owner(path) is { } target && !Paths.Equals(target, requested))
                throw Conflict(path, target);
        }
    }

    internal IEnumerable<IGrouping<string, string>> RecoveryTargets()
    {
        var active = BrowserScenarios.ActiveRecords(root).Select(r => r.Path).Where(published.ContainsKey);
        return active.GroupBy(path => published[path], Paths);
    }

    private string? Owner(string path)
    {
        published.TryGetValue(path, out var owner);
        var file = Path.Combine(root, path);
        if (!File.Exists(file)) return owner;
        if (new FileInfo(file).Length > 4_194_304) throw Conflict(path);
        var text = File.ReadAllText(file);
        var start = text.IndexOf(BrowserScenarios.RecordBegin, StringComparison.Ordinal);
        if (start < 0) return owner;
        if (text[..start].Split('\n').Any(line => line.Trim() == BrowserScenarios.Historical))
            throw new ArgumentException($"Archived observation {path} cannot be refreshed.");
        if (owner is not null) return owner;
        return HeaderTarget(text, start, path);
    }

    private string? HeaderTarget(string text, int start, string path)
    {
        // Only the SDK header inside this file's generated block can supply a hint.
        // Never execute Markdown or inherit other paths listed in the same command.
        var header = text[(start + BrowserScenarios.RecordBegin.Length)..].TrimStart().Split('\n', 2)[0];
        if (!header.StartsWith("_Generated by the C-Sweet scenario runner", StringComparison.Ordinal)) return null;
        var parts = header.Split("rerun `", 2, StringSplitOptions.None);
        if (parts.Length != 2 || parts[1].IndexOf('`') is not > 0) throw Conflict(path);
        var command = parts[1].Split('`', 2)[0];
        if (!WorkItemVerifications.ScenarioRecords(command).Any(p => Paths.Equals(Relative(p), path))) throw Conflict(path);
        return Target(command);
    }

    // A conflicted capture cannot pass the normal SDK inventory. Only refresh if BOTH
    // projections are readable SDK blocks for this exact path and agree on the target.
    internal IEnumerable<IGrouping<string, string>> GeneratedConflicts(IntegrationRepair repair)
    {
        var pending = new Dictionary<string, string>(Paths);
        foreach (var path in repair.Remaining(root, includeGenerated: true))
        {
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            var text = File.ReadAllText(Path.Combine(root, Relative(path)));
            if (IntegrationRepair.GeneratedSides(text) is not { } sides) continue;
            var start = text.IndexOf(BrowserScenarios.RecordBegin, StringComparison.Ordinal);
            var target = HeaderTarget(sides.Left, start, path);
            if (target is null || !Paths.Equals(target, HeaderTarget(sides.Right, start, path))) continue;
            if (published.TryGetValue(path, out var bound) && !Paths.Equals(bound, target)) continue;
            BrowserScenarios.Command(target, [path]);
            pending[path] = target;
        }
        return pending.Keys.GroupBy(path => pending[path], Paths);
    }

    private void Claim(Dictionary<string, string> owners, string record, string target)
    {
        var path = Relative(record);
        if (owners.TryGetValue(path, out var other) && !Paths.Equals(target, other)) throw Conflict(path, other);
        owners[path] = target;
    }

    private string Target(string command) => Relative(command.Split(' ', StringSplitOptions.RemoveEmptyEntries)[2]);

    private string Relative(string value)
    {
        var path = value.Replace('\\', '/');
        if (Path.IsPathRooted(path) || path.Split('/').Contains("..")) throw Conflict(value);
        var current = root;
        foreach (var part in path.Split('/'))
        {
            current = Path.Combine(current, part);
            if (Path.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new ArgumentException("Browser evidence paths cannot contain links.");
        }
        return Path.GetRelativePath(root, current).Replace('\\', '/');
    }

    private static ArgumentException Conflict(string path, string? target = null) =>
        new($"Bind {path} to exactly one browser output." + (target is null ? "" : $" Retain its binding to {target}."));
}
