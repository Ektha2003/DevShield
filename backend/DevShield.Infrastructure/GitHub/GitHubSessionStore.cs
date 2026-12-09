using System.Security.Cryptography;
using System.Text;
using DevShield.Application;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public sealed class GitHubSessionStore(ApplicationDbContext database, TimeProvider time) : IGitHubSessionStore
{
    public async Task<SessionGrant> SignInAsync(GitHubIdentity identity, CancellationToken cancellationToken)
    {
        if (identity.Id <= 0 || string.IsNullOrWhiteSpace(identity.Login) || identity.Login.Length > 100)
        {
            throw new GitHubAuthorizationException();
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, $"github-user:{identity.Id}", cancellationToken);
        var user = await database.Users.SingleOrDefaultAsync(item => item.GitHubUserId == identity.Id, cancellationToken);
        if (user is null)
        {
            user = new User { GitHubUserId = identity.Id, Login = identity.Login };
            database.Users.Add(user);
        }

        user.Login = identity.Login;
        user.DisplayName = identity.Name is { Length: <= 200 } ? identity.Name : null;
        if (!await database.Workspaces.AnyAsync(item => item.PersonalOwnerId == user.Id, cancellationToken))
        {
            var workspace = new Workspace { Name = $"{identity.Login}'s workspace", PersonalOwnerId = user.Id };
            database.Workspaces.Add(workspace);
            database.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = workspace.Id, UserId = user.Id, Role = WorkspaceRole.Owner
            });
        }

        var grant = Issue(user.Id, Guid.NewGuid(), time.GetUtcNow().AddDays(14));
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return grant;
    }

    public async Task<SessionGrant?> RotateAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var hash = IntegrationSecrets.Hash(refreshToken);
        var family = await database.RefreshTokens.AsNoTracking().Where(item => item.TokenHash == hash)
            .Select(item => (Guid?)item.SessionId).SingleOrDefaultAsync(cancellationToken);
        if (family is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, $"session:{family}", cancellationToken);
        var current = await database.RefreshTokens.SingleAsync(item => item.TokenHash == hash, cancellationToken);
        var now = time.GetUtcNow();
        SessionGrant? replacement = null;
        if (current.RevokedAtUtc is not null)
        {
            await RevokeFamilyAsync(family.Value, now, cancellationToken);
        }
        else if (current.ExpiresAtUtc > now)
        {
            current.RevokedAtUtc = now;
            replacement = Issue(current.UserId, current.SessionId, current.ExpiresAtUtc);
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return replacement;
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var hash = IntegrationSecrets.Hash(refreshToken);
        var family = await database.RefreshTokens.Where(item => item.TokenHash == hash)
            .Select(item => (Guid?)item.SessionId).SingleOrDefaultAsync(cancellationToken);
        if (family is null)
        {
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, $"session:{family}", cancellationToken);
        await RevokeFamilyAsync(family.Value, time.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<bool> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return database.RefreshTokens.AnyAsync(item => item.UserId == userId && item.SessionId == sessionId &&
            item.RevokedAtUtc == null && item.ExpiresAtUtc > now, cancellationToken);
    }

    public async Task<SignedInUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await database.Users.AsNoTracking().SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var memberships = await (from member in database.WorkspaceMembers
            join workspace in database.Workspaces on member.WorkspaceId equals workspace.Id
            where member.UserId == userId
            orderby workspace.Name, workspace.Id
            select new WorkspaceMembership(workspace.Id, workspace.Name, member.Role)).ToListAsync(cancellationToken);
        return new SignedInUser(user.Id, user.Login, user.DisplayName, memberships);
    }

    private SessionGrant Issue(Guid userId, Guid sessionId, DateTimeOffset expires)
    {
        var token = IntegrationSecrets.RandomToken();
        database.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId, SessionId = sessionId, TokenHash = IntegrationSecrets.Hash(token), ExpiresAtUtc = expires
        });
        return new SessionGrant(userId, sessionId, token, expires);
    }

    private Task<int> RevokeFamilyAsync(Guid family, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.RefreshTokens.Where(item => item.SessionId == family && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAtUtc, now)
                .SetProperty(item => item.UpdatedAtUtc, now), cancellationToken);
}

public static class IntegrationSecrets
{
    public static string RandomToken() => Base64Url(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

internal static class IntegrationLocks
{
    public static Task<int> LockAsync(ApplicationDbContext database, string key, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);

    public static Task<bool> TryLockAsync(ApplicationDbContext database, string key, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<bool>(
            $"""SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS "Value" """)
            .SingleAsync(cancellationToken);
}
