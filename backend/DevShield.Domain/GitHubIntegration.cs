namespace DevShield.Domain;

public sealed class GitHubChallenge : Entity
{
    public required string StateHash { get; init; }
    public required string BrowserHash { get; init; }
    public required string Purpose { get; init; }
    public Guid? UserId { get; init; }
    public Guid? WorkspaceId { get; init; }
    public Guid? SessionId { get; init; }
    public long? InstallationNumber { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public DateTimeOffset? UsedAtUtc { get; set; }
}

public sealed class WorkflowRunObservation : RepositoryEntity
{
    public long ProviderRunId { get; init; }
    public int Attempt { get; init; }
    public long WorkflowId { get; set; }
    public required string HeadSha { get; init; }
    public required string Status { get; set; }
    public string? Conclusion { get; set; }
    public DateTimeOffset ProviderUpdatedAtUtc { get; set; }
}
