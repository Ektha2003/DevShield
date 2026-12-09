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
    IncompleteVerification
}

public enum IntentStatus
{
    Draft,
    Approved,
    Rejected,
    Superseded
}

public enum ProtectionRuleType
{
    ProtectedPath,
    ContractInvariant,
    RequiredWorkflow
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
