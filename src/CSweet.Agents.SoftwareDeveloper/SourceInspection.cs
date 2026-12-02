using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CSweet.Agents.SoftwareDeveloper;

internal sealed partial class SourceInspection(string root)
{
    private readonly Utf8WorkspaceFileStore store = new(root);

    [Description("Find several literal symbols in one source file in one call. Returns numbered matches with adjacent lines suitable for one-based edits. Use fromLine to continue.")]
    internal async Task<string> SearchAsync(string fileName, string[] terms, CancellationToken cancellationToken, int fromLine = 1)
    {
        if (fromLine < 1 || terms is not { Length: >= 1 and <= 6 } ||
            terms.Any(term => string.IsNullOrWhiteSpace(term) || term.Length > 128))
            return "Supply one to six literal terms and a starting line of 1 or greater.";
        var text = await store.ReadAsync(fileName, cancellationToken);
        if (text is null) return "File was not found.";
        return Context(text, terms, fromLine, cancellationToken);
    }

    internal static string Context(string text, string[] terms, int fromLine, CancellationToken cancellationToken)
    {
        var matches = terms.Distinct(StringComparer.Ordinal).ToDictionary(term => term, _ => new List<int>());
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int index = fromLine - 1; index < lines.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (term, hits) in matches)
                if (hits.Count < 3 && lines[index].Contains(term, StringComparison.Ordinal)) hits.Add(index);
        }
        var selected = new SortedSet<int>();
        var output = new StringBuilder();
        foreach (var (term, hits) in matches)
        {
            output.AppendLine(hits.Count == 0 ? $"{term}: no match from line {fromLine}" :
                $"{term}: {string.Join(", ", hits.Take(2).Select(i => i + 1))}" +
                (hits.Count == 3 ? $" (more from line {hits[2] + 1})" : ""));
            foreach (var hit in hits.Take(2))
                for (int i = Math.Max(0, hit - 2); i <= Math.Min(lines.Length - 1, hit + 2); i++) selected.Add(i);
        }
        foreach (var i in selected)
            output.AppendLine($"{i + 1}: {lines[i][..Math.Min(lines[i].Length, 180)]}");
        return output.ToString();
    }

    // Only these single-file, read-only shell forms may reuse a result. A pipeline, redirect,
    // option that can invoke a program, or compound command always follows the normal shell path.
    [GeneratedRegex("""^(?:(?:grep|rg) -(?:n|nF|Fn) (?<term>[A-Za-z_]\w*|'[A-Za-z_][\w ]*'|"[A-Za-z_][\w ]*")|sed -n '[1-9]\d*(?:,[1-9]\d*)?p') (?<file>[A-Za-z0-9_][A-Za-z0-9_./-]*\.(?:[cm]?[jt]sx?|py|cs|json|md|html|css|rs|go))\z""", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleLookup();

    internal sealed record Snapshot(string Digest, string Text, string Term);

    internal async Task<Snapshot?> ReadLookupAsync(string command, CancellationToken token)
    {
        var match = SimpleLookup().Match(command);
        if (!match.Success) return null;
        var path = match.Groups["file"].Value;
        if (path.Split('/').Contains("..")) return null;
        try
        {
            if (new FileInfo(Path.Combine(root, path)).Length > 1_048_576) return null;
            var content = await store.ReadAsync(path, token);
            return content is null ? null : new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))),
                content, match.Groups["term"].Value.Trim('\'', '"'));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { return null; }
    }
}
