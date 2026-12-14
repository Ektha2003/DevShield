using DevShield.Domain;

namespace DevShield.Application;

public sealed record GitHubIdentity(long Id, string Login, string? Name);
public sealed record GitHubInstallationInfo(long Id, long AppId, long AccountId, string Login, string AccountType,
    DateTimeOffset? SuspendedAt);
public sealed record GitHubRepositoryInfo(long Id, string FullName, string DefaultBranch, bool Private);
public sealed record GitHubPullInfo(int Number, string Title, string State, long? HeadRepositoryId,
    string BaseSha, string HeadSha, string? BaseBranch = null, bool Draft = false,
    string? Author = null, string? SourceBranch = null);

public sealed record ClaimableInstallation(long Id, string Login);
public interface IGitHubClaimGateway
{
    string ClaimAuthorizationUrl(string state, string verifier);
    Task<string?> ExchangeClaimAsync(string code, string verifier, CancellationToken token);
    Task<IReadOnlyList<ClaimableInstallation>> AccessibleInstallationsAsync(string userToken, CancellationToken token);
}

public interface IGitHubGateway
{
    string AuthorizationUrl(string state, string verifier);
    string InstallationUrl(string state);
    Task<string?> ExchangeAsync(string code, string verifier, CancellationToken cancellationToken);
    Task<GitHubIdentity> IdentityAsync(string token, CancellationToken cancellationToken);
    Task<GitHubInstallationInfo?> InstallationAsync(long id, CancellationToken cancellationToken);
    Task<bool> CanAdministerAsync(string token, GitHubIdentity user, GitHubInstallationInfo installation,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubRepositoryInfo>> RepositoriesAsync(long installationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubPullInfo>> OpenPullsAsync(long installation, long repository, CancellationToken cancellationToken);
    Task<GitHubPullInfo> PullAsync(long installationId, string fullName, int number, CancellationToken cancellationToken);
    void Invalidate(long installationId);
}

public sealed record SessionGrant(Guid UserId, Guid SessionId, string RefreshToken, DateTimeOffset ExpiresAt);
public sealed record WorkspaceMembership(Guid Id, string Name, WorkspaceRole Role);
public sealed record SignedInUser(Guid Id, string Login, string? DisplayName, IReadOnlyList<WorkspaceMembership> Workspaces);

public interface IGitHubSessionStore
{
    Task<SessionGrant> SignInAsync(GitHubIdentity identity, CancellationToken cancellationToken);
    Task<SessionGrant?> RotateAsync(string refreshToken, CancellationToken cancellationToken);
    Task RevokeAsync(string refreshToken, CancellationToken cancellationToken);
    Task<bool> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken);
    Task<SignedInUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken);
}

public class GitHubUnavailableException(string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class MissingGitHubSettingException(string key)
    : GitHubUnavailableException($"Configure the backend setting GitHub:{key}.");

public enum GitHubExchangeFailure { Credentials, Callback, Code, Email, Unknown }

public sealed class GitHubExchangeException(GitHubExchangeFailure failure)
    : Exception("GitHub could not exchange the authorization code.")
{
    public GitHubExchangeFailure Failure { get; } = failure;
}

public sealed class GitHubAuthorizationException : Exception;
