using System.Text.Json;
using DevShield.Domain;

namespace DevShield.Application.IntentLock;

public sealed record IntentSeverity(FindingSeverity ScopeViolation = FindingSeverity.High,
    FindingSeverity ContractViolation = FindingSeverity.Critical, FindingSeverity RegressionFailure = FindingSeverity.Critical);

public sealed record TestSelector(long WorkflowId, string WorkflowPath, string RecipeSha256, string Job, string? ArtifactName = null);

public sealed record IntentRuleSpec(ProtectionRuleType Type, string? Path = null, string? Selector = null,
    string? Method = null, TestSelector? Test = null, string? Assertion = null, JsonElement? Expected = null,
    FindingSeverity Severity = FindingSeverity.High, string? Description = null);

public sealed record IntentDefinition(string[] AllowedPaths, string[]? ProtectedPaths = null,
    IntentRuleSpec[]? ProtectedContracts = null, TestSelector[]? RequiredTests = null,
    IntentRuleSpec[]? BehaviourAssertions = null, IntentSeverity? Severity = null,
    string? ExpectedBehaviour = null, string? PreserveBehaviour = null);

public sealed record WriteIntent(string Title, string Description, string TargetBranch, IntentDefinition Definition,
    Guid? PullRequestId = null, int? IssueNumber = null, int? PullRequestNumber = null);
public sealed record WriteRule(string Title, IntentRuleSpec Rule);
public sealed record IntentView(Guid Id, Guid IntentId, Guid RepositoryId, Guid? PullRequestId, int? IssueNumber,
    string Title, string Description, string TargetBranch, int Version, IntentStatus Status, Guid CreatedBy,
    Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IntentDefinition? Definition);
public sealed record RuleView(Guid Id, string RuleId, int PolicyVersion, string Title, IntentRuleSpec Rule);
public sealed record WriteOverride(string RuleId, string HeadSha, string Reason, string? Path);
public sealed record OverrideView(Guid Id, string RuleId, string HeadSha, string Reason, string? Path, Guid CreatedBy,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? RevokedAtUtc);
public sealed record IntentPullView(Guid Id, int Number, string Title, string? TargetBranch, string HeadSha);

public sealed record PolicyRule(string Id, IntentRuleSpec Spec);
public sealed record PinnedOverride(Guid Id, string RuleId, string? Path);
public sealed record IntentInputs(Guid? IntentVersionId, int PolicyVersion, bool BranchMismatch, IntentDefinition? Intent,
    PolicyRule[] Rules, PinnedOverride[] Overrides);
public sealed record IntentWork(string MergeBaseSha, string TargetBaseSha, string HeadSha,
    IReadOnlyList<ChangedPath> Files, bool Complete, string? Limitation, bool RevisionUnavailable = false, string? HeadBranch = null);
public sealed record ChangedPath(string Path, string? PreviousPath, string Status, string? Patch);
public enum ArtifactState { Present, Missing, Unavailable }
public sealed record RuleArtifact(ArtifactState State, string? Text = null);
public sealed record TestProof(string Status, string Reason, long? RunId = null, int? Attempt = null, long? JobId = null,
    DevShield.Application.Pipeline.ApprovedArtifact? Artifact = null);
public sealed record CheckedFile(RuleArtifact Base, RuleArtifact Head);
public sealed record IntentEvaluation(IntentWork Work, IntentInputs Inputs, IReadOnlyDictionary<string, CheckedFile> Artifacts,
    IReadOnlyDictionary<TestSelector, TestProof> Tests);
public sealed record IntentFinding(string RuleId, FindingCategory Category, FindingSeverity Severity, string? Path,
    int? Line, string Explanation, string Evidence, string Remediation, Guid? OverrideId = null);

public interface IIntentGitHubSource
{
    Task<IntentWork> CompareAsync(long installationId, long repositoryId, string fullName, int number,
        string targetBase, string head, string? targetBranch, CancellationToken cancellationToken);
    Task<IntentEvaluation> FetchEvidenceAsync(long installationId, long repositoryId, string fullName,
        IntentWork work, IntentInputs inputs, CancellationToken cancellationToken);
}

public sealed class IntentValidationException(string message) : Exception(message);
public sealed class IntentConflictException(string message) : Exception(message);
