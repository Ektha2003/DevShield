using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.IntentLock;

public sealed class IntentDiscoveryService(ApplicationDbContext db, IGitHubGateway github,
    IIntentDiscovery source, IIntentGitHubSource comparison) : IIntentApproval
{
    private Task<IntentRepository?> Resolve(Guid user, Guid workspace, Guid id, CancellationToken token) =>
        (from r in new RepositoryCatalog(db).VisibleRepositories(user, workspace)
         join i in db.GitHubInstallations on r.GitHubInstallationId equals i.Id
         where r.Id == id && i.WorkspaceId == workspace && i.SuspendedAtUtc == null
         select new IntentRepository(i.GitHubInstallationId, r.GitHubRepositoryId, r.FullName)).SingleOrDefaultAsync(token);

    public async Task<T?> ReadAsync<T>(Guid user, Guid workspace, Guid id,
        Func<IIntentDiscovery, IntentRepository, CancellationToken, Task<T>> read, CancellationToken token) where T : class
    {
        if (await Resolve(user, workspace, id, token) is not { } repo) return null;
        var data = await read(source, repo, token);
        return await Resolve(user, workspace, id, token) == repo ? data : null;
    }

    public async Task<IntentChanges> ChangesAsync(IntentRepository repo, int number, CancellationToken token)
    {
        var pull = await Pull(repo, number, token);
        var delta = await comparison.CompareAsync(repo.Installation, repo.Repository, repo.FullName, number,
            pull.BaseSha, pull.HeadSha, pull.BaseBranch, token);
        var paths = delta.Files.SelectMany(f => new[] { f.Path, f.PreviousPath }).OfType<string>()
            .Where(IntentValidation.CanonicalPath).Distinct(StringComparer.Ordinal).ToArray();
        return new(delta.TargetBaseSha, delta.HeadSha, paths, delta.Complete, delta.Limitation);
    }

    public async Task<GitHubPullInfo> ReviewAsync(Guid user, Guid workspace, Guid repository, int number,
        string branch, IntentDefinition? definition, CancellationToken token)
    {
        var repo = await Resolve(user, workspace, repository, token) ?? throw new GitHubAuthorizationException();
        var pull = await Pull(repo, number, token);
        if (pull.BaseBranch != branch) throw new IntentConflictException("Select the current pull request base branch.");
        if (definition is not null) await source.ValidateBaselineAsync(repo, pull.BaseSha, definition, token);
        if (await Resolve(user, workspace, repository, token) != repo) throw new GitHubAuthorizationException();
        return pull;
    }

    private async Task<GitHubPullInfo> Pull(IntentRepository repo, int number, CancellationToken token)
    {
        if (number <= 0) throw new IntentValidationException("Select a pull request.");
        // The repository-scoped list validates the base repository ID and excludes closed PRs.
        var pull = (await github.OpenPullsAsync(repo.Installation, repo.Repository, token))
            .SingleOrDefault(item => item.Number == number);
        if (pull is null || !GitHubGateway.Eligible(pull, repo))
            throw new IntentConflictException("Choose an open, non-draft pull request from this repository.");
        return pull;
    }
}
