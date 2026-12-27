using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

/// <summary>Map a declared static output ID to its directory. SDK receipts always name physical paths.</summary>
internal sealed class BrowserOutput
{
    private readonly string root;
    private readonly string? id;
    private readonly string? directory;

    internal BrowserOutput(string root)
    {
        this.root = root;
        var file = RepositoryPipeline.Resolve(root, ".csweet/pipeline.json");
        if (file is null || new FileInfo(file).Length > RepositoryPipelineRules.MaximumDeclarationBytes) return;
        try
        {
            var plan = RepositoryPipelineRules.Parse(File.ReadAllBytes(file));
            var site = plan.Outputs.SingleOrDefault(o => o.Kind == "static-site");
            if (site is null || BrowserRecordBindings.Paths.Equals(site.Id, site.Path) ||
                plan.Outputs.Count(o => o.Id == site.Id) != 1) return;
            id = site.Id;
            directory = site.Path;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            // Pipeline preflight owns invalid declarations. They cannot establish aliases.
        }
    }

    internal string Resolve(string build)
    {
        if (build != id || directory is null) return build;
        if (Path.Exists(Path.Combine(root, build)))
            throw new ArgumentException($"Output ID {build} also names a workspace path. Use distinct names and the physical output directory.");
        BrowserSmokeCheck.Command(directory, false);
        return directory;
    }
}
