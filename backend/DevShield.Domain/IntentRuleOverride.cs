namespace DevShield.Domain;

public sealed class IntentRuleOverride : RepositoryEntity
{
    public Guid PullRequestId { get; init; }
    public required string HeadSha { get; init; }
    public required string RuleId { get; init; }
    public Guid? DevelopmentIntentId { get; init; }
    public int PolicyRevision { get; init; }
    public string? Path { get; init; }
    public required string Reason { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}
