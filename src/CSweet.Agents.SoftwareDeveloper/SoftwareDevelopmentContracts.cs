namespace CSweet.Agents.SoftwareDeveloper;

public sealed record DevelopmentStageOutput(
    Guid RepositoryId,
    string Provider,
    string DeliveryKind,
    string SourceBranch,
    string CommitSha,
    Uri? PullRequestUrl,
    string Summary,
    IReadOnlyList<string> ChangedFiles,
    IReadOnlyList<SoftwareDevelopmentValidation> Validations,
    bool ResubmitsIntegratedCandidate = false);

public sealed record SoftwareDevelopmentRequest(
    string? Objective,
    IReadOnlyList<string>? Requirements,
    IReadOnlyList<string>? AcceptanceCriteria,
    IReadOnlyList<string>? Constraints = null);

public sealed record SoftwareDevelopmentResponse(
    Guid WorkId,
    string Report,
    DateTimeOffset CompletedAt);

public sealed record SoftwareDevelopmentOutcome(
    string Summary,
    IReadOnlyList<string> ChangedFiles,
    IReadOnlyList<SoftwareDevelopmentValidation> Validations,
    IReadOnlyList<string>? RemainingRisks = null,
    IReadOnlyList<FindingResolution>? FindingResolutions = null)
{
    internal List<ReviewCommandPair> InvalidReviewPairs { get; init; } = [];
    // Only the verifier can produce this signal. Never infer it from a tool's text or model JSON.
    internal string? MutatingCheck { get; init; }
    internal IReadOnlyList<string> UnprovenFixes { get; init; } = [];
    public string? BrowserBuildDirectory { get; init; }
    public string[]? BrowserObservationRecords { get; init; }
}

/// <summary>How the developer answered one prior review finding, identified by its prompt ID (for example R1.2).</summary>
public sealed record FindingResolution(
    string FindingId,
    string Resolution,
    string Evidence)
{
    public string? RegressionCommand { get; init; }
    public string? FailureDiagnostic { get; init; }
    public string? NegativeControlCommand { get; init; }
    public string[]? FixtureArguments { get; init; }

    // A finding may already be resolved on the retained base. An offered
    // control still has to prove the assertion without claiming a new edit.
    internal bool ExpandedFixture { get; init; }
    internal bool RequiresRegressionProof => Resolution == FindingResolutionKinds.Fixed || ExpandedFixture;
}

public sealed record SoftwareDevelopmentValidation(
    string Command,
    bool Succeeded,
    int ExitCode,
    string? DiagnosticExcerpt = null);
