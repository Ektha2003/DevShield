using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using DevShield.Application;
using DevShield.Application.Scanning;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway : IRepositoryScanSource
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public async Task<PinnedRepository> PinAsync(long installation, long repository, CancellationToken cancellationToken)
    {
        var token = await IssueScanTokenAsync(installation, repository, cancellationToken);
        var remote = await GetAsync<ScanRepository>($"repositories/{repository}", token, cancellationToken);
        if (remote.Id != repository || !SafeName(remote.Owner.Login) || !SafeName(remote.Name) ||
            string.IsNullOrWhiteSpace(remote.DefaultBranch))
        {
            throw new GitHubAuthorizationException();
        }

        var prefix = RepoPrefix(remote.Owner.Login, remote.Name);
        var branch = string.Join('/', remote.DefaultBranch.Split('/').Select(Uri.EscapeDataString));
        var gitRef = await GetAsync<GitRef>($"{prefix}/git/ref/heads/{branch}", token, cancellationToken);
        ValidateSha(gitRef.Object.Sha);
        var commit = await GetAsync<GitCommit>($"{prefix}/git/commits/{gitRef.Object.Sha}", token, cancellationToken);
        ValidateSha(commit.Tree.Sha);
        return new PinnedRepository(remote.Id, remote.Owner.Login, remote.Name, remote.DefaultBranch,
            gitRef.Object.Sha, commit.Tree.Sha, remote.Size);
    }

    public async Task<SourceSnapshot> ReadAsync(long installation, PinnedRepository pin, ScanLimits limits,
        CancellationToken cancellationToken)
    {
        if (pin.SizeKiB > limits.MaxRepositoryKiB)
        {
            return new SourceSnapshot([], ["repository-size-limit"]);
        }

        ValidateSha(pin.TreeSha);
        if (!SafeName(pin.Owner) || !SafeName(pin.Name))
        {
            throw new GitHubAuthorizationException();
        }

        var token = await IssueScanTokenAsync(installation, pin.Id, cancellationToken);
        var prefix = RepoPrefix(pin.Owner, pin.Name);
        var limitations = new HashSet<string>(StringComparer.Ordinal);
        var tree = await ReadTreeAsync(prefix, pin.TreeSha, token, limits, limitations, cancellationToken);
        var files = new List<ScanSourceFile>();
        long total = 0;
        var requestedFiles = 0;
        var blobs = tree.Where(item => item.Type == "blob").DistinctBy(item => item.Path).ToArray();
        var excluded = blobs.Count(item => ScanFileSelection.Excluded(item.Path, limits));
        var eligible = blobs.Where(item => item.Mode is "100644" or "100755" &&
            ScanFileSelection.Kind(item.Path, limits) is not null).ToArray();
        var sensitive = 0;
        foreach (var entry in eligible.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            if (cancellationToken.IsCancellationRequested && files.Count > 0)
            {
                limitations.Add("retrieval-interrupted");
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var kind = entry.Type == "blob" && entry.Mode is "100644" or "100755"
                ? ScanFileSelection.Kind(entry.Path, limits) : null;
            if (kind is null)
            {
                continue;
            }

            if (requestedFiles >= limits.MaxFiles)
            {
                limitations.Add("file-count-limit");
                break;
            }

            if (entry.Size is not int size || size < 0 || size > limits.MaxFileBytes)
            {
                limitations.Add("file-size-limit");
                continue;
            }

            if (total + size > limits.MaxTotalBytes)
            {
                limitations.Add("total-byte-limit");
                break;
            }

            total += size;
            requestedFiles++;
            ValidateSha(entry.Sha);
            try
            {
                var blob = await GetAsync<GitBlob>($"{prefix}/git/blobs/{entry.Sha}", token, cancellationToken);
                var text = Decode(blob, entry.Sha, size);
                if (text is null)
                {
                    limitations.Add("unsupported-blob");
                    files.Add(new ScanSourceFile(entry.Path, entry.Sha, size, kind, null));
                    continue;
                }

                if (IsSensitiveOrGenerated(text))
                {
                    sensitive++;
                    continue;
                }

                files.Add(new ScanSourceFile(entry.Path, entry.Sha, size, kind, text));
            }
            catch (GitHubUnavailableException) when (files.Count > 0)
            {
                limitations.Add("github-retrieval-interrupted");
                break;
            }
            catch (OperationCanceledException) when (files.Count > 0 && cancellationToken.IsCancellationRequested)
            {
                limitations.Add("retrieval-interrupted");
                break;
            }
        }

        return new SourceSnapshot(files, limitations.Order(StringComparer.Ordinal).ToArray(),
            new FileInventory(blobs.Length, eligible.Length - sensitive, excluded + sensitive,
                blobs.Length - excluded - eligible.Length));
    }

    private async Task<IReadOnlyList<GitTreeEntry>> ReadTreeAsync(string prefix, string sha, string token,
        ScanLimits limits, HashSet<string> limitations, CancellationToken cancellationToken)
    {
        var recursive = await GetAsync<GitTree>($"{prefix}/git/trees/{sha}?recursive=1", token, cancellationToken);
        if (!recursive.Truncated)
        {
            return recursive.Tree;
        }

        var entries = new List<GitTreeEntry>();
        var pending = new Queue<(string Sha, string Path)>();
        pending.Enqueue((sha, ""));
        var requests = 0;
        while (pending.Count > 0 && requests < limits.MaxTreeRequests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            requests++;
            var (treeSha, pathPrefix) = pending.Dequeue();
            ValidateSha(treeSha);
            var current = await GetAsync<GitTree>($"{prefix}/git/trees/{treeSha}", token, cancellationToken);
            if (current.Truncated)
            {
                limitations.Add("github-tree-truncated");
            }

            foreach (var entry in current.Tree)
            {
                var path = pathPrefix + entry.Path;
                if (entry.Type == "tree")
                {
                    if (!ScanFileSelection.ExcludedDirectory(path, limits) && pending.Count + requests < limits.MaxTreeRequests)
                    {
                        pending.Enqueue((entry.Sha, path + "/"));
                    }
                    else if (!ScanFileSelection.ExcludedDirectory(path, limits))
                    {
                        limitations.Add("tree-request-limit");
                    }
                }
                else if (entry.Type == "blob")
                {
                    entries.Add(entry with { Path = path });
                    if (entries.Count >= limits.MaxFiles * 4)
                    {
                        limitations.Add("tree-entry-limit");
                        return entries;
                    }
                }
            }
        }

        return entries;
    }

    private async Task<string> IssueScanTokenAsync(long installation, long repository, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, ApiUrl($"app/installations/{installation}/access_tokens"),
            await SignAppJwtAsync(cancellationToken),
            JsonContent.Create(new { repository_ids = new[] { repository }, permissions = new { contents = "read" } }),
            cancellationToken);
        var result = await ReadAsync<InstallationToken>(response, cancellationToken);
        if (string.IsNullOrWhiteSpace(result.Token) || result.ExpiresAt <= time.GetUtcNow().AddMinutes(2))
        {
            throw new GitHubUnavailableException("GitHub returned an invalid scan token.");
        }

        return result.Token;
    }

    private static string? Decode(GitBlob blob, string sha, int expectedSize, bool stripBom = true)
    {
        if (blob.Sha != sha || blob.Size != expectedSize || blob.Encoding != "base64" ||
            blob.Content.Length > (long)expectedSize * 2 + 64)
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(blob.Content);
            if (bytes.Length != expectedSize || bytes.Contains((byte)0))
            {
                return null;
            }

            var text = StrictUtf8.GetString(bytes);
            return stripBom ? text.TrimStart('\uFEFF') : text;
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        {
            return null;
        }
    }

    private static bool IsSensitiveOrGenerated(string text) =>
        text.Contains("PRIVATE KEY-----", StringComparison.Ordinal) ||
        text.AsSpan(0, Math.Min(text.Length, 512)).Contains("<auto-generated", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal);

    private static bool SafeName(string name) => name.Length is > 0 and <= 100 && name is not ("." or "..") &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static void ValidateSha(string sha)
    {
        if (sha.Length != 40 || !sha.All(Uri.IsHexDigit))
        {
            throw new GitHubUnavailableException("GitHub returned an invalid git object identifier.");
        }
    }

    private static string RepoPrefix(string owner, string name) =>
        $"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}";

    private sealed record ScanRepository(long Id, string Name, Account Owner,
        [property: JsonPropertyName("default_branch")] string DefaultBranch, long Size);
    private sealed record GitRef(GitObject Object);
    private sealed record GitCommit(GitObject Tree);
    private sealed record GitObject(string Sha);
    private sealed record GitTree(bool Truncated, List<GitTreeEntry> Tree);
    private sealed record GitTreeEntry(string Path, string Type, string Mode, string Sha, int? Size);
    private sealed record GitBlob(string Sha, int Size, string Encoding, string Content);
}
