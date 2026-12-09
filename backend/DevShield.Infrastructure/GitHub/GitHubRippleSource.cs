using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway : ICodeRippleSource
{
    public async Task<PinnedRepository> PinRevisionAsync(long installation, long repository, string commit,
        CancellationToken token)
    {
        ValidateSha(commit);
        var access = await IssueScanTokenAsync(installation, repository, token);
        var remote = await GetAsync<ScanRepository>($"repositories/{repository}", access, token);
        if (remote.Id != repository || !SafeName(remote.Owner.Login) || !SafeName(remote.Name))
        {
            throw new GitHubAuthorizationException();
        }

        var prefix = RepoPrefix(remote.Owner.Login, remote.Name);
        var pinned = await GetAsync<GitCommit>($"{prefix}/git/commits/{commit}", access, token);
        ValidateSha(pinned.Tree.Sha);
        return new PinnedRepository(repository, remote.Owner.Login, remote.Name, remote.DefaultBranch,
            commit, pinned.Tree.Sha, remote.Size);
    }

    public async Task<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>> ReadPairsAsync(long installation,
        long repository, string fullName, IntentWork comparison, IReadOnlyList<RippleArtifactPair> paths, CancellationToken token)
    {
        var prefix = IntentPrefix(fullName);
        var access = await IssueScanTokenAsync(installation, repository, token);
        var reader = new IntentArtifactReader(this, prefix, access);
        var files = new Dictionary<RippleArtifactPair, CheckedFile>();
        foreach (var path in paths.Distinct().Take(100))
        {
            token.ThrowIfCancellationRequested();
            var before = await ReadSideAsync(path.BeforePath, comparison.MergeBaseSha);
            var after = await ReadSideAsync(path.AfterPath, comparison.HeadSha);
            files[path] = new CheckedFile(before, after);
        }

        return files;

        Task<RuleArtifact> ReadSideAsync(string? path, string commit)
        {
            if (path is null)
            {
                return Task.FromResult(new RuleArtifact(ArtifactState.Missing));
            }

            var limits = new ScanLimits();
            var sensitive = path.Split('/').Any(part => part.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("privatekey", StringComparison.OrdinalIgnoreCase));
            return !sensitive && !ScanFileSelection.ExcludedDirectory(path, limits) &&
                (ScanFileSelection.Kind(path, limits) is not null ||
                    Path.GetExtension(path).ToLowerInvariant() is ".json" or ".yaml" or ".yml")
                ? reader.ReadAsync(commit, path, token)
                : Task.FromResult(new RuleArtifact(ArtifactState.Unavailable));
        }
    }
}
