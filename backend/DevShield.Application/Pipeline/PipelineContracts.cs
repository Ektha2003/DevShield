using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;

namespace DevShield.Application.Pipeline;

public enum RiskLevel { Low, Medium, High, Critical }
public sealed class RiskPolicy
{
    public RiskLevel ConfirmedFloor { get; init; } = RiskLevel.Medium;
    public RiskLevel PotentialCeiling { get; init; } = RiskLevel.High;
    public RiskLevel IncompleteFloor { get; init; } = RiskLevel.Medium;
}

public sealed record RiskReason(string Category, int Count, RiskLevel Level, string Explanation);
public sealed record PipelineRisk(RiskLevel Level, int Confirmed, int Potential, int Informational, int Incomplete,
    bool RequiredVerificationComplete, bool RequiredVerificationPassed, IReadOnlyList<RiskReason> Reasons, bool HasRequiredViolation = false)
{
    public string Verdict(AnalysisStatus status) => status switch
    {
        AnalysisStatus.Cancelled => "Cancelled",
        _ when HasRequiredViolation => "Blocked",
        _ when !RequiredVerificationComplete => "Incomplete",
        _ when RequiredVerificationPassed => "Passed",
        _ => "Blocked"
    };
}
public sealed record RiskEvidence(string Engine, FindingCategory Category, FindingSeverity Severity, bool Overridden);
public sealed record PipelineInputs(string? TargetBranch, IntentInputs Intent, RippleInputs Ripple, RiskPolicy Policy);
public sealed record PipelineSummary(PipelineRisk Risk, string IntentStatus, string ImpactStatus, string[] Coverage,
    string RegressionStatus = "Not verified", Scanning.FileCoverage? BaseFiles = null,
    Scanning.FileCoverage? HeadFiles = null, IReadOnlyDictionary<string, string>? Stages = null);
public sealed record ReportProgress(Guid WorkspaceId, Guid RepositoryId, Guid AnalysisId, string HeadSha,
    AnalysisStatus Status, int Progress);

public interface IPipelineProgress
{
    Task PublishAsync(ReportProgress progress, CancellationToken token);
}

public sealed record CheckAnnotation(string Path, int Line, string Level, string Message);
public sealed record PipelineCheck(long InstallationId, long RepositoryId, string FullName, string HeadSha,
    string ExternalId, string ReportUrl, string Status, string? Conclusion, string Summary, CheckAnnotation[] Annotations,
    long? KnownId, string? PreviousExternalId = null);

public interface IPipelineCheckGateway
{
    Task<long> PublishAsync(PipelineCheck check, CancellationToken token);
}

public sealed record ApprovedArtifact(long Id, string Digest, int Total, int Passed, int Failed, int Skipped);
public sealed record PipelineReport(Guid Id, Guid RepositoryId, Guid PullRequestId, string BaseSha, string HeadSha,
    string? MergeBaseSha, AnalysisStatus Status, int Progress, RiskLevel? RiskLevel, PipelineSummary? Summary,
    string? CheckState, DateTimeOffset CreatedAtUtc, DateTimeOffset? FinishedAtUtc, DateTimeOffset? SupersededAtUtc,
    Guid? IntentVersionId, int PolicyVersion, string? RepositoryFullName = null, int? PullRequestNumber = null,
    string? PullRequestTitle = null, CheckConclusion? CheckConclusion = null);
public sealed record PullDetails(Guid Id, Guid RepositoryId, int Number, string Title, string? TargetBranch,
    string BaseSha, string HeadSha, DateTimeOffset? ClosedAtUtc, Guid? ActiveAnalysisId);
public sealed record PipelineFinding(Guid Id, Guid AnalysisId, string Engine, string Rule, FindingCategory Category,
    FindingSeverity Severity, FindingConfidence Confidence, string? Path, int? Line, string Summary,
    string? Evidence, string? Remediation, string? DetectionStatus, string? BaseSha, string? HeadSha, Guid? OverrideId);
public sealed record RegressionResult(long WorkflowId, long RunId, int Attempt, long JobId, string Job, string HeadSha,
    CheckConclusion? Conclusion, ApprovedArtifact? Artifact);
public sealed record RegressionVerification(long WorkflowId, string Job, string? ArtifactName, string Status, string Reason);
public sealed record RegressionReport(string HeadSha, RegressionVerification[] Required, RegressionResult[] Verified);
public sealed record DashboardSummary(int Total, int Queued, int Running, int Partial, int Failed, int Cancelled,
    int Low, int Medium, int High, int Critical);
public sealed record DashboardDay(DateOnly Day, int Total, int High, int Critical, int Incomplete);

public static class PipelineRiskCalculator
{
    public static PipelineRisk Calculate(IEnumerable<RiskEvidence> source, RiskPolicy policy, bool requiredEngineFinished)
    {
        var evidence = source.ToArray();
        var confirmed = evidence.Where(item => !item.Overridden && item.Category == FindingCategory.ConfirmedViolation).ToArray();
        var potential = evidence.Where(item => !item.Overridden && item.Category == FindingCategory.PotentialImpact).ToArray();
        var informational = evidence.Count(item => item.Overridden || item.Category == FindingCategory.Informational);
        var gaps = evidence.Where(item => item.Category == FindingCategory.IncompleteVerification).ToArray();
        var requiredComplete = requiredEngineFinished && !gaps.Any(item => item.Engine == "IntentLock");
        var requiredPassed = requiredComplete && !confirmed.Any(item => item.Engine == "IntentLock");
        var reasons = new List<RiskReason>();
        if (confirmed.Length > 0)
        {
            reasons.Add(new("Confirmed", confirmed.Length, Max(policy.ConfirmedFloor, Highest(confirmed)),
                "Confirmed findings use their highest severity and the configured confirmed floor."));
        }

        if (potential.Length > 0)
        {
            reasons.Add(new("Potential", potential.Length, Min(policy.PotentialCeiling, Highest(potential)),
                "Potential impact is capped by the configured advisory ceiling."));
        }

        if (gaps.Length > 0 || !requiredComplete)
        {
            reasons.Add(new("Incomplete", gaps.Length, policy.IncompleteFloor,
                "Verification gaps apply the configured incomplete floor."));
        }

        if (informational > 0)
        {
            reasons.Add(new("Informational", informational, RiskLevel.Low,
                "Informational and overridden observations are retained for review."));
        }

        return new PipelineRisk(reasons.Select(reason => reason.Level).DefaultIfEmpty(RiskLevel.Low).Max(),
            confirmed.Length, potential.Length, informational, gaps.Length, requiredComplete, requiredPassed, reasons,
            confirmed.Any(item => item.Engine == "IntentLock"));
    }

    private static RiskLevel Highest(IEnumerable<RiskEvidence> evidence) => evidence.Select(item => item.Severity switch
    {
        FindingSeverity.Critical => RiskLevel.Critical,
        FindingSeverity.High => RiskLevel.High,
        FindingSeverity.Medium => RiskLevel.Medium,
        _ => RiskLevel.Low
    }).Max();

    private static RiskLevel Max(RiskLevel left, RiskLevel right) => left > right ? left : right;
    private static RiskLevel Min(RiskLevel left, RiskLevel right) => left < right ? left : right;
}
