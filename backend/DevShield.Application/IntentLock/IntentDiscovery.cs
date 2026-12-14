namespace DevShield.Application.IntentLock;

public sealed record IntentRepository(long Installation, long Repository, string FullName);
public sealed record IntentPullOption(int Number, string Title, string? Author, string? SourceBranch,
    string? TargetBranch, string Status, bool Eligible, string HeadSha);
public sealed record WorkflowOption(long Id, string Name, string Path, string State);
public sealed record IntentOptions(string FullName, string DefaultBranch, string[] Branches,
    IntentPullOption[] Pulls, WorkflowOption[] Workflows, string[] Limitations);
public sealed record ContractOption(string Path, string Method, string Route);
public sealed record IntentTree(string CommitSha, string[] Files, ContractOption[] Contracts, string[] Limitations);
public sealed record IntentChanges(string BaseSha, string HeadSha, string[] Paths, bool Complete, string? Limitation);
public sealed record WorkflowBaseline(string CommitSha, string RecipeSha256, string[] Jobs,
    string[] ArtifactPrefixes, long? RunId, string? Limitation);

public interface IIntentDiscovery
{
    Task<IntentOptions> OptionsAsync(IntentRepository repo, CancellationToken token);
    Task<IntentTree> TreeAsync(IntentRepository repo, string branch, CancellationToken token);
    Task<WorkflowBaseline> WorkflowAsync(IntentRepository repo, string branch, long workflowId, CancellationToken token);
    Task ValidateBaselineAsync(IntentRepository repo, string sha, IntentDefinition definition, CancellationToken token);
}
public interface IIntentApproval
{
    Task<GitHubPullInfo> ReviewAsync(Guid user, Guid workspace, Guid repository, int number,
        string branch, IntentDefinition? definition, CancellationToken token);
}
