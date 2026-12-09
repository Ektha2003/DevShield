namespace DevShield.Domain;

public abstract class Entity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public void Stamp(DateTimeOffset utcNow, bool created)
    {
        if (created)
        {
            CreatedAtUtc = utcNow;
        }

        UpdatedAtUtc = utcNow;
    }
}

public abstract class WorkspaceEntity : Entity
{
    public required Guid WorkspaceId { get; init; }
}

public abstract class RepositoryEntity : WorkspaceEntity
{
    public required Guid RepositoryId { get; init; }
}

public sealed class User : Entity
{
    public long GitHubUserId { get; init; }
    public required string Login { get; set; }
    public string? DisplayName { get; set; }
}

public sealed class Workspace : Entity
{
    public required string Name { get; init; }
    public Guid? PersonalOwnerId { get; init; }
}

public sealed class WorkspaceMember : WorkspaceEntity
{
    public Guid UserId { get; init; }
    public WorkspaceRole Role { get; set; }
}

public sealed class RefreshToken : Entity
{
    public Guid UserId { get; init; }
    public required string TokenHash { get; init; }
    public Guid SessionId { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class GitHubInstallation : WorkspaceEntity
{
    public long GitHubInstallationId { get; init; }
    public long GitHubAccountId { get; init; }
    public required string AccountLogin { get; init; }
    public DateTimeOffset? SuspendedAtUtc { get; set; }
}

public sealed class Repository : WorkspaceEntity
{
    public Guid GitHubInstallationId { get; set; }
    public long GitHubRepositoryId { get; init; }
    public required string FullName { get; set; }
    public required string DefaultBranch { get; set; }
    public RepositoryStatus Status { get; set; }
}

public sealed class RepositoryGrant : RepositoryEntity
{
    public Guid UserId { get; init; }
}

public sealed class RepositoryScan : RepositoryEntity
{
    public required string CommitSha { get; init; }
    public required string AnalyzerVersion { get; init; }
    public ScanStatus Status { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public string? CoverageJson { get; set; }
    public string? DefaultBranch { get; init; }
    public string? TreeSha { get; init; }
    public string? RepositoryOwner { get; init; }
    public string? RepositoryName { get; init; }
    public long RepositorySizeKiB { get; init; }
    public Guid? RequestedByUserId { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public DateTimeOffset? RetryAtUtc { get; set; }
    public int Attempts { get; set; }
    public int Progress { get; set; }
}

public sealed class Branch : RepositoryEntity
{
    public required string Name { get; init; }
    public required string HeadSha { get; init; }
}

public sealed class PullRequest : RepositoryEntity
{
    public int Number { get; set; }
    public required string Title { get; set; }
    public required string BaseSha { get; set; }
    public required string HeadSha { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public string? BaseBranch { get; set; }
}

public sealed class PullRequestFile : RepositoryEntity
{
    public Guid PullRequestId { get; init; }
    public required string HeadSha { get; init; }
    public required string Path { get; init; }
    public string? PreviousPath { get; set; }
    public required string ChangeType { get; init; }
}

public sealed class DevelopmentIntent : RepositoryEntity
{
    public Guid? PullRequestId { get; init; }
    public Guid IntentKey { get; init; }
    public string? Title { get; init; }
    public string? TargetBranch { get; init; }
    public int? IssueNumber { get; init; }
    public string? DefinitionJson { get; init; }
    public int Revision { get; set; }
    public Guid AuthorUserId { get; init; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public required string Rationale { get; init; }
    public IntentStatus Status { get; set; }
}

public sealed class IntentScope : RepositoryEntity
{
    public Guid DevelopmentIntentId { get; init; }
    public required string PathPattern { get; init; }
}

public sealed class ProtectionRule : RepositoryEntity
{
    public int PolicyRevision { get; set; }
    public required string RuleKey { get; init; }
    public ProtectionRuleType Type { get; set; }
    public required string ConfigurationJson { get; init; }
    public string? Title { get; init; }
    public bool IsDeleted { get; init; }
}

public sealed class CodeSymbol : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public required string SymbolKey { get; init; }
    public required string Path { get; init; }
    public required string Kind { get; init; }
    public int StartLine { get; set; }
    public string? Name { get; init; }
    public string? EvidenceKind { get; init; }
}

public sealed class DependencyNode : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public Guid? CodeSymbolId { get; set; }
    public required string NodeKey { get; init; }
    public required string Kind { get; init; }
    public string? Label { get; init; }
    public string? Path { get; init; }
}

public sealed class DependencyEdge : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public Guid SourceNodeId { get; init; }
    public Guid TargetNodeId { get; init; }
    public required string Kind { get; init; }
    public string? EvidenceKind { get; init; }
}

public sealed class ApiContract : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public required string Path { get; init; }
    public required string Format { get; init; }
    public required string ContentHash { get; init; }
}

public sealed class BehaviourSnapshot : RepositoryEntity
{
    public Guid RepositoryScanId { get; init; }
    public required string RuleKey { get; init; }
    public required string EvidenceJson { get; init; }
}

public sealed class AnalysisRun : RepositoryEntity
{
    public Guid PullRequestId { get; init; }
    public Guid? DevelopmentIntentId { get; set; }
    public int PolicyRevision { get; set; }
    public required string BaseSha { get; init; }
    public required string HeadSha { get; init; }
    public required string AnalyzerVersion { get; init; }
    public required string InputFingerprint { get; init; }
    public AnalysisStatus Status { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public string? MergeBaseSha { get; set; }
    public string? IntentInputsJson { get; init; }
    public string? IntentEvidenceJson { get; set; }
    public string? IntentVerdict { get; set; }
    public DateTimeOffset? LeaseUntilUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public int IntentAttempts { get; set; }
    public string? ImpactInputsJson { get; init; }
    public string? ImpactResultJson { get; set; }
    public int ImpactAttempts { get; set; }
    public string? PipelineInputsJson { get; init; }
    public string? PipelineInputKey { get; init; }
    public string? PipelineSummaryJson { get; set; }
    public int? PipelineRiskLevel { get; set; }
    public int PipelineProgress { get; set; }
    public int PipelineAttempts { get; set; }
    public string? CheckState { get; set; }
    public int CheckAttempts { get; set; }
    public DateTimeOffset? CheckRetryAtUtc { get; set; }
}

public sealed class AnalysisFinding : RepositoryEntity
{
    public Guid AnalysisRunId { get; init; }
    public required string Engine { get; init; }
    public required string RuleKey { get; init; }
    public required string Summary { get; init; }
    public FindingSeverity Severity { get; set; }
    public FindingConfidence Confidence { get; set; }
    public FindingCategory Category { get; set; }
    public string? Path { get; set; }
    public int? Line { get; set; }
    public string? EvidenceJson { get; set; }
    public string? BaseSha { get; init; }
    public string? HeadSha { get; init; }
    public string? Remediation { get; init; }
    public string? DetectionStatus { get; init; }
    public Guid? OverrideId { get; init; }
}

public sealed class RegressionTestRun : RepositoryEntity
{
    public Guid AnalysisRunId { get; init; }
    public long GitHubWorkflowId { get; init; }
    public long GitHubRunId { get; init; }
    public int Attempt { get; set; }
    public required string TestedSha { get; init; }
    public CheckConclusion? Conclusion { get; set; }
}

public sealed class RegressionTestResult : RepositoryEntity
{
    public Guid RegressionTestRunId { get; init; }
    public long GitHubJobId { get; init; }
    public required string JobName { get; init; }
    public CheckConclusion? Conclusion { get; set; }
    public string? ArtifactJson { get; init; }
}

public sealed class GitHubCheckRun : RepositoryEntity
{
    public Guid AnalysisRunId { get; set; }
    public long? GitHubCheckRunId { get; set; }
    public required string HeadSha { get; init; }
    public required string Engine { get; init; }
    public CheckConclusion? Conclusion { get; set; }
}

public sealed class WebhookDelivery : WorkspaceEntity
{
    public Guid GitHubInstallationId { get; init; }
    public Guid? RepositoryId { get; set; }
    public required string DeliveryId { get; init; }
    public required string EventType { get; init; }
    public DateTimeOffset? ProcessedAtUtc { get; set; }
    public string? EventMetadataJson { get; init; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public string? FailureCode { get; set; }
}

public sealed class Notification : WorkspaceEntity
{
    public Guid UserId { get; init; }
    public required string Kind { get; init; }
    public required string Message { get; init; }
    public DateTimeOffset? ReadAtUtc { get; set; }
}

public sealed class AuditLog : WorkspaceEntity
{
    public Guid? ActorUserId { get; set; }
    public Guid? RepositoryId { get; set; }
    public required string Action { get; init; }
    public required string TargetType { get; init; }
    public Guid? TargetId { get; set; }
    public string? MetadataJson { get; set; }
}
