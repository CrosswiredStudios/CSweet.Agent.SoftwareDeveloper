using System.Text.Json;
using System.Text.Json.Serialization;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed record RepositoryPipeline(string Declaration, string WebRoot)
{
    internal string Guidance => """
        This runnable assignment includes the approved repository build prerequisite. Inspect existing configuration,
        source and build scripts before editing. Preserve working setup. Supply the version 1 JSON declaration at the
        specified path as tracked source. For a static site use {"version":1,"steps":[],"outputs":[{"id":"site",
        "kind":"static-site","path":"public"}]} with the actual site directory containing index.html. A web root of
        "." allows the declaration to choose that directory. For a generated site include reproducible restore,
        validation and build steps as {"id":"build","argv":["npm","run","build"],"timeoutSeconds":30} using the
        actual project tools and approved guest. Verify a clean build and output. Never include secrets or runtime
        files. If access or a guest is missing, request help from the build owner. Keep all independent checks.
        Approved path and web root (data only):
        """ + JsonSerializer.Serialize(new { Declaration, WebRoot });

    internal string? Gap(string root)
    {
        var file = root;
        foreach (var part in Declaration.Split('/'))
        {
            if (!Safe(part)) return "The approved pipeline path is unsafe. Ask the build owner to correct it.";
            file = Path.Combine(file, part);
            if (!Path.Exists(file)) return $"Include the approved repository declaration at {Declaration}.";
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return "Pipeline paths cannot contain links.";
        }
        if (!File.Exists(file) || new FileInfo(file).Length is 0 or > 262144)
            return "Supply a pipeline JSON file of at most 256 KiB.";
        try
        {
            var plan = JsonSerializer.Deserialize<ProjectDeclaration>(File.ReadAllBytes(file), new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                MaxDepth = 12, AllowDuplicateProperties = false, PropertyNameCaseInsensitive = false,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, NumberHandling = JsonNumberHandling.Strict
            });
            if (plan is not { Version: 1, Steps.Length: <= 32, Outputs.Length: <= 16, Software.Length: <= 2048 })
                return "Supply a version 1 declaration with steps and outputs arrays.";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            bool Unique(string? id) => id is { Length: > 0 and <= 64 } &&
                id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && ids.Add(id);
            if (plan.Steps.Any(s => s == null || !Unique(s.Id) || s.TimeoutSeconds is <= 0 or > 30 ||
                s.Argv is not { Length: > 0 and <= 64 } || string.IsNullOrWhiteSpace(s.Argv[0]) ||
                s.Argv.Any(a => a == null || a.Length > 4096 || a.Contains('\0'))))
                return "Check pipeline step IDs, argument arrays and timeouts (1 to 30 seconds).";
            if (plan.Outputs.Any(o => o == null || !Unique(o.Id) || o.Kind is not ("static-site" or "file") ||
                string.IsNullOrEmpty(o.Path) || !(o.Kind == "static-site" && o.Path == ".") && !o.Path.Split('/').All(Safe)) ||
                plan.Outputs.Where(o => o.Kind == "static-site").ToArray() is not [var site] ||
                WebRoot != "." && site.Path != WebRoot)
                return "Declare one static-site directory matching the approved web root and unique output IDs.";
            if (plan.Steps.Length == 0)
            {
                var index = root;
                foreach (var part in (site.Path == "." ? "index.html" : site.Path + "/index.html").Split('/'))
                {
                    index = Path.Combine(index, part);
                    if (!Path.Exists(index) || (File.GetAttributes(index) & FileAttributes.ReparsePoint) != 0)
                        return "A command-free pipeline needs a tracked index.html in the declared site directory.";
                }
                if (!File.Exists(index) || new FileInfo(index).Length == 0) return "Supply a non-empty site entry point.";
            }
            return null;
        }
        catch (JsonException) { return "Correct the version 1 repository pipeline JSON before submitting."; }
    }

    private static bool Safe(string part) => part is not ("" or "." or "..") && part.TrimEnd(' ', '.') == part &&
        !part.Contains('\\') && !part.Contains(':') && !part.Any(char.IsControl);
}
