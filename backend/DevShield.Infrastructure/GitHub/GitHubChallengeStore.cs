using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public sealed class GitHubChallengeStore(ApplicationDbContext database, TimeProvider time)
{
    public async Task<(string State, string Verifier)> CreateAsync(string purpose, CancellationToken cancellationToken,
        Guid? userId = null, Guid? workspaceId = null, Guid? sessionId = null, long? installationNumber = null)
    {
        var state = IntegrationSecrets.RandomToken();
        var browser = IntegrationSecrets.RandomToken();
        var expires = time.GetUtcNow().AddMinutes(purpose == "install" ? 25 : 10);
        database.Add(new GitHubChallenge
        {
            StateHash = IntegrationSecrets.Hash(state), BrowserHash = IntegrationSecrets.Hash(browser),
            Purpose = purpose, UserId = userId, WorkspaceId = workspaceId, SessionId = sessionId,
            InstallationNumber = installationNumber, ExpiresAtUtc = expires
        });
        await database.SaveChangesAsync(cancellationToken);
        return (state, browser);
    }

    public async Task<GitHubChallenge?> ConsumeAsync(
        string? state, string? browser, string purpose, CancellationToken cancellationToken)
    {
        if (state?.Length != 43 || browser?.Length != 43)
        {
            return null;
        }

        var hash = IntegrationSecrets.Hash(state);
        var browserHash = IntegrationSecrets.Hash(browser);
        var now = time.GetUtcNow();
        var matches = database.Set<GitHubChallenge>().Where(item => item.StateHash == hash &&
            item.BrowserHash == browserHash && item.Purpose == purpose && item.UsedAtUtc == null &&
            item.ExpiresAtUtc > now);
        var match = await matches.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (match is null)
        {
            return null;
        }

        return await matches.ExecuteUpdateAsync(update => update.SetProperty(item => item.UsedAtUtc, now)
            .SetProperty(item => item.UpdatedAtUtc, now), cancellationToken) == 1 ? match : null;
    }
}
