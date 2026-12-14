namespace DevShield.Domain;

public enum WorkspaceRole
{
    Developer,
    Reviewer,
    Owner
}

public enum RepositoryStatus
{
    Pending,
    Connected,
    Disconnected,
    Suspended
}

public enum AnalysisStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
    Partial
}

public enum FindingSeverity
{
    Info,
    Low,
    Medium,
    High,
    Critical
}

public enum FindingConfidence
{
    Unknown,
    Low,
    Medium,
    High,
    Confirmed
}

public enum FindingCategory
{
    ConfirmedViolation,
    PotentialImpact,
    IncompleteVerification,
    Informational
}

public enum IntentStatus
{
    Draft = 0,
    Active = 1,
    Cancelled = 2,
    Superseded = 3,
    Completed = 4,
    Archived = 5
}

public enum ProtectionRuleType
{
    ProtectedPath,
    ProtectedApiContract,
    RequiredRegressionTest,
    AllowedPath,
    ProtectedMethodSignature,
    ProtectedConfiguration,
    BehaviourAssertion
}

public enum CheckConclusion
{
    Success,
    Failure,
    Neutral,
    Cancelled,
    Skipped,
    TimedOut,
    ActionRequired
}

public enum ScanStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
    Partial
}
