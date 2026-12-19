using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed record RepositoryPipeline(string Declaration, string WebRoot, PipelineGuest[]? Guests = null)
{
    internal string Guidance => RepositoryPipelinePreflight.Guide +
        "\nThe optional environment is a single object, never an array. Omit it for a command-free site or a bound guest." +
        "\nApproved path, web root and verified guest options (data only, null means unavailable):\n" +
        JsonSerializer.Serialize(new { Declaration, WebRoot, Guests }, JsonSerializerOptions.Web);

    internal string? Gap(string root)
    {
        try
        {
            var file = Resolve(Declaration);
            if (file == null) return $"Include the approved repository declaration at {Declaration} without links.";
            if (new FileInfo(file).Length > RepositoryPipelineRules.MaximumDeclarationBytes)
                return "Supply a pipeline JSON file of at most 256 KiB.";
            return RepositoryPipelinePreflight.Check(File.ReadAllBytes(file), WebRoot, Lockfiles(root), Read, Guests);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "Check repository file access, size and paths before retrying pipeline validation.";
        }

        string? Resolve(string path)
        {
            if (!RepositoryPipelineRules.ValidPath(path)) return null;
            var file = root;
            foreach (var part in path.Split('/'))
            {
                if (part.TrimEnd(' ', '.') != part || part.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals(".csweet", StringComparison.OrdinalIgnoreCase) && path != ".csweet/pipeline.json")
                    return null;
                file = Path.Combine(file, part);
                if (!Path.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return null;
            }
            return File.Exists(file) ? file : null;
        }

        byte[]? Read(string path)
        {
            var file = Resolve(path);
            if (file == null || RepositorySourcePolicy.IsGeneratedOrDependencyPath(path)) return null;
            var limit = RepositoryPipelineRules.IsLockfile(path) ? RepositoryPipelineRules.MaximumLockfileBytes : 16777216;
            return new FileInfo(file).Length <= limit ? File.ReadAllBytes(file) : null;
        }

        IEnumerable<string> Lockfiles(string directory)
        {
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals(".csweet", StringComparison.OrdinalIgnoreCase) ||
                    RepositorySourcePolicy.IsGeneratedOrDependencyPath(entry.Name)) continue;
                if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    foreach (var child in Lockfiles(entry.FullName)) yield return child;
                }
                else if (entry.Name == "package-lock.json")
                    yield return Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
            }
        }
    }
}
