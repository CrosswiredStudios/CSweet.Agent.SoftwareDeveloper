using CSweet.Agent.SDK;
using CSweet.Memory;
using CSweet.WorkManagement.Contracts;
using System.Text.RegularExpressions;

namespace CSweet.Agents.SoftwareDeveloper;

internal static partial class VerificationMemory
{
    internal const string Lesson = "Dispatcher verification: exercise the public selector, observe the intended runner execute, and inject a recognizable failure in a disposable copy to verify the caller reports failure.";

    [GeneratedRegex(@"\b(dispatch(?:er|es|ing)?|wrapper|test selector|scenario runner)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Routing();

    internal static bool Relevant(WorkItem item) =>
        Routing().IsMatch(string.Join("\n", new[] { item.Title, item.Description }.Concat(item.Planning?.Requirements ?? []).Concat(item.Planning?.AcceptanceCriteria ?? []))) ||
        ScenarioVerifierPreReview.NamedScenarios(item).Length > 0;

    private static MemoryNamespace? Employee(AgentRuntimeContext context) =>
        Guid.TryParse(context.BusinessId, out var org) && Guid.TryParse(context.Identity?.EmployeeId, out var employee)
            ? EmployeeMemoryNamespaces.Employee(org.ToString("D"), employee.ToString("D"), "csweet") : null;

    internal static async Task<string?> RecallAsync(AgentRuntimeContext context, CancellationToken token)
    {
        if (Employee(context) is not { } ns) return null;
        try
        {
            await using var store = new CSweetPlatformMemoryStore(context.Platform);
            var records = await store.SearchAsync(new(ns.Partition, ns.Scope, "dispatcher verification", Limit: 1,
                Layers: new HashSet<MemoryLayer> { MemoryLayer.Episodic }), token);
            var match = records.FirstOrDefault(r => r.Layer == MemoryLayer.Episodic &&
                r.Content.StartsWith(Lesson + "\nVerified checkpoint: ", StringComparison.Ordinal));
            // Use only the reviewed procedure text; arbitrary retrieved prose cannot alter the assignment.
            return match is null ? null : $"{Lesson} Source: memory episode {match.Id:D}. Apply only when relevant to the approved criteria.";
        }
        catch (Exception error) when (OptionalMemoryUnavailable(error)) { return null; } // Optional enrichment.
    }

    private static bool OptionalMemoryUnavailable(Exception error) =>
        error is PlatformCapabilityException or IOException or HttpRequestException or TimeoutException;

    internal static async Task RememberAsync(AgentRuntimeContext context, string checkpoint, CancellationToken token)
    {
        if (Employee(context) is not { } ns) return;
        try
        {
            await using var store = new CSweetPlatformMemoryStore(context.Platform);
            var now = DateTimeOffset.UtcNow;
            await store.AppendEpisodeAsync(new(Guid.NewGuid(), ns.Partition, ns.Scope,
                Lesson + "\nVerified checkpoint: " + checkpoint, "text/plain", new("verification", checkpoint),
                checkpoint, now, now, "dispatcher-verification:" + checkpoint), token);
        }
        catch (Exception error) when (OptionalMemoryUnavailable(error)) { } // Recording a lesson cannot invalidate a measured result.
    }
}
