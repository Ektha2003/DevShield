using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway : IIntentGitHubSource
{
    private const int MaxPatch = 24_000;
    private static readonly HashSet<string> HostedRunnerLabels = new(StringComparer.OrdinalIgnoreCase)
        { "ubuntu-latest", "ubuntu-24.04", "ubuntu-22.04", "windows-latest", "windows-2025", "windows-2022",
            "macos-latest", "macos-15", "macos-14", "macos-26" };

    public async Task<IntentWork> CompareAsync(long installationId, long repositoryId, string fullName, int number,
        string targetBase, string head, string? targetBranch, CancellationToken cancellationToken)
    {
        ValidateSha(targetBase);
        ValidateSha(head);
        var prefix = IntentPrefix(fullName);
        var token = await IssueIntentTokenAsync(installationId, repositoryId, cancellationToken, includeActions: false);
        var current = await GetAsync<IntentPull>($"{prefix}/pulls/{number}", token, cancellationToken);
        if (current.State != "open" || current.Draft || current.Head.Repo?.Id != repositoryId || current.Number != number)
        {
            return new IntentWork(targetBase, targetBase, head, [], false, "Unsupported or closed pull request.", RevisionUnavailable: true);
        }

        if (current.Base.Sha != targetBase || current.Head.Sha != head ||
            (targetBranch is not null && current.Base.Ref != targetBranch))
        {
            return new IntentWork(targetBase, targetBase, head, [], false, "The pull request changed after this run was queued.", RevisionUnavailable: true);
        }

        // The compare endpoint binds file names and patches to immutable revisions, unlike the live PR files endpoint.
        var compare = await GetAsync<GitComparison>($"{prefix}/compare/{targetBase}...{head}?per_page=1", token, cancellationToken);
        ValidateSha(compare.MergeBase.Sha);
        var files = (compare.Files ?? []).Where(item => item.Status is "added" or "modified" or "removed" or "renamed")
            .Take(300).Select(item => new ChangedPath(item.Filename, item.PreviousFilename, item.Status,
                item.Patch is { Length: <= MaxPatch } ? item.Patch : null)).ToArray();
        var complete = current.ChangedFiles is >= 0 and <= 300 && files.Length == current.ChangedFiles &&
            files.Select(item => item.Path).Distinct(StringComparer.Ordinal).Count() == files.Length;
        return new IntentWork(compare.MergeBase.Sha, targetBase, head, files, complete,
            complete ? null : "GitHub's pinned comparison supplied a capped or unsupported file inventory.", HeadBranch: current.Head.Ref);
    }

    public async Task<IntentEvaluation> FetchEvidenceAsync(long installationId, long repositoryId, string fullName,
        IntentWork work, IntentInputs inputs, CancellationToken cancellationToken)
    {
        var rules = IntentEvaluator.EffectiveRules(inputs).ToArray();
        var paths = rules.Where(item => item.Spec.Type is ProtectionRuleType.ProtectedMethodSignature or
                ProtectionRuleType.ProtectedApiContract or ProtectionRuleType.ProtectedConfiguration ||
                item.Spec.Type == ProtectionRuleType.BehaviourAssertion && item.Spec.Assertion != "test")
            .Select(item => item.Spec.Path!).Distinct(StringComparer.Ordinal).Take(40).ToArray();
        var selectors = rules.Where(item => item.Spec.Type == ProtectionRuleType.RequiredRegressionTest ||
                item.Spec.Type == ProtectionRuleType.BehaviourAssertion && item.Spec.Assertion == "test")
            .Select(item => item.Spec.Test!).Distinct().Take(30).ToArray();
        var artifacts = new Dictionary<string, CheckedFile>(StringComparer.Ordinal);
        var tests = new Dictionary<TestSelector, TestProof>();
        if (paths.Length == 0 && selectors.Length == 0)
        {
            return new IntentEvaluation(work, inputs, artifacts, tests);
        }

        var prefix = IntentPrefix(fullName);
        var token = await IssueIntentTokenAsync(installationId, repositoryId, cancellationToken,
            includeActions: selectors.Length > 0);
        var reads = new IntentArtifactReader(this, prefix, token);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            artifacts[path] = new CheckedFile(await reads.ReadAsync(work.MergeBaseSha, path, cancellationToken),
                await reads.ReadAsync(work.HeadSha, path, cancellationToken));
        }

        foreach (var selector in selectors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                tests[selector] = await VerifyTestAsync(prefix, token, repositoryId, work, selector, reads, cancellationToken);
            }
            catch (GitHubAuthorizationException)
            {
                tests[selector] = new TestProof("unknown", "GitHub denied access to the configured workflow or jobs.");
            }
        }

        return new IntentEvaluation(work, inputs, artifacts, tests);
    }

    private async Task<TestProof> VerifyTestAsync(string prefix, string token, long repositoryId, IntentWork work,
        TestSelector selector, IntentArtifactReader reads, CancellationToken cancellationToken)
    {
        var path = selector.WorkflowPath;
        var expected = selector.RecipeSha256;
        var baseline = await reads.ReadAsync(work.TargetBaseSha, path, cancellationToken);
        var head = await reads.ReadAsync(work.HeadSha, path, cancellationToken);
        if (baseline.Text is null || head.Text is null || !MatchesRecipe(expected, baseline) || !MatchesRecipe(expected, head))
        {
            return new TestProof(baseline.Text is null || head.Text is null ? "unknown" : "untrusted",
                "The configured workflow recipe hash could not be verified at both revisions.");
        }
        if (!RecipeTrust.Supported(baseline.Text) || RecipeTrust.ChangesVerification(work))
        {
            return new TestProof("untrusted", "Unsupported workflow references, incomplete change list or changes to verification files. Review separately against the trusted base.");
        }

        var ready = new List<IntentWorkflowRun>();
        for (var page = 1; page <= 5; page++)
        {
            using var response = await SendAsync(HttpMethod.Get,
                ApiUrl($"{prefix}/actions/workflows/{selector.WorkflowId}/runs?head_sha={work.HeadSha}&per_page=100&page={page}"),
                token, null, cancellationToken);
            var result = await ReadAsync<IntentWorkflowPage>(response, cancellationToken);
            ready.AddRange(result.WorkflowRuns.Where(item => item.WorkflowId == selector.WorkflowId &&
                item.HeadSha == work.HeadSha && item.HeadRepository?.Id == repositoryId &&
                item.Repository?.Id == repositoryId && !string.IsNullOrEmpty(work.HeadBranch) &&
                item.HeadBranch == work.HeadBranch &&
                item.Event is "push" or "workflow_dispatch" && (item.Path == path ||
                    item.Path.StartsWith(path + "@", StringComparison.Ordinal))));
            if (!HasNextPage(response))
            {
                break;
            }

            if (page == 5)
            {
                return new TestProof("unknown", "GitHub workflow pagination reached the verification limit.");
            }
        }

        var run = ready.OrderByDescending(item => item.Id).FirstOrDefault();
        if (run is { Status: "queued" or "requested" or "waiting" or "in_progress" or "pending" })
            return new TestProof("pending", "Waiting for GitHub Actions to complete.", run.Id, run.Attempt);
        if (run?.Conclusion == "cancelled")
            return new TestProof("cancelled", "The workflow was cancelled.", run.Id, run.Attempt);
        if (run is null || run.Status != "completed" || run.Attempt <= 0 || run.Conclusion is not ("failure" or "success"))
        {
            return new TestProof("unknown", "No completed eligible workflow run matches the pinned head.", run?.Id, run?.Attempt);
        }

        var jobs = new List<IntentTestJob>();
        for (var page = 1; page <= 5; page++)
        {
            using var response = await SendAsync(HttpMethod.Get,
                ApiUrl($"{prefix}/actions/runs/{run.Id}/attempts/{run.Attempt}/jobs?per_page=100&page={page}"),
                token, null, cancellationToken);
            var result = await ReadAsync<IntentJobPage>(response, cancellationToken);
            jobs.AddRange(result.Jobs.Where(job => job.Name == selector.Job));
            if (!HasNextPage(response))
            {
                break;
            }

            if (page == 5)
            {
                return new TestProof("unknown", "GitHub job pagination reached the verification limit.", run.Id, run.Attempt);
            }
        }

        if (jobs.Count != 1 || jobs[0] is not { Status: "completed", HeadSha: { } sha } match ||
            sha != work.HeadSha || match.Labels.Contains("self-hosted", StringComparer.OrdinalIgnoreCase) ||
            !match.Labels.Any(HostedRunnerLabels.Contains) || match.RunnerGroup != "GitHub Actions")
        {
            return new TestProof("unknown", "The job identity, tested head or hosted runner could not be established.",
                run.Id, run.Attempt);
        }

        if (match.Conclusion == "success" && run.Conclusion != "success")
            return new TestProof("unknown", "The selected job passed but the workflow did not succeed.", run.Id, run.Attempt);
        var proof = new TestProof(match.Conclusion switch { "success" => "pass", "failure" => "fail", _ => "unknown" },
            $"GitHub reports the selected job's conclusion as {KnownConclusion(match.Conclusion)}.",
            run.Id, run.Attempt, match.Id);
        if (selector.ArtifactName is not { } artifactName || proof.Status == "unknown")
        {
            return proof;
        }

        var artifact = await ReadApprovedArtifactAsync(prefix, token, repositoryId, work.HeadSha, run, match,
            artifactName, cancellationToken);
        if (artifact is null || (proof.Status == "pass" && artifact.Failed != 0) ||
            (proof.Status == "fail" && artifact.Failed == 0))
        {
            return proof.Status == "fail"
                ? proof with { Reason = "The trusted job failed. Its configured artifact did not validate." }
                : proof with { Status = "missing-artifact", Reason = "The required artifact is missing, invalid or inconsistent." };
        }

        return proof with { Artifact = artifact };
    }

    private static string KnownConclusion(string? conclusion) => conclusion switch
    {
        "success" or "failure" or "cancelled" or "skipped" or "timed_out" or "neutral" => conclusion,
        _ => "unverified"
    };

    internal static string RecipeHash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static bool MatchesRecipe(string expected, RuleArtifact artifact) =>
        string.Equals(expected, RecipeHash(artifact.Text!),
            StringComparison.OrdinalIgnoreCase);

    private async Task<string> IssueIntentTokenAsync(long installation, long repository, CancellationToken cancellationToken,
        bool includeActions = true)
    {
        var permissions = new Dictionary<string, string> { ["contents"] = "read", ["pull_requests"] = "read" };
        if (includeActions)
        {
            permissions.Add("actions", "read");
        }

        using var response = await SendAsync(HttpMethod.Post, ApiUrl($"app/installations/{installation}/access_tokens"),
            await SignAppJwtAsync(cancellationToken), JsonContent.Create(new
            {
                repository_ids = new[] { repository },
                permissions
            }), cancellationToken);
        var result = await ReadAsync<InstallationToken>(response, cancellationToken);
        return string.IsNullOrWhiteSpace(result.Token) || result.ExpiresAt <= time.GetUtcNow().AddMinutes(2)
            ? throw new GitHubUnavailableException("GitHub returned an invalid IntentLock token.") : result.Token;
    }

    private static string IntentPrefix(string fullName)
    {
        var parts = fullName.Split('/');
        return parts.Length == 2 && parts.All(SafeName)
            ? RepoPrefix(parts[0], parts[1]) : throw new GitHubAuthorizationException();
    }

    private sealed class IntentArtifactReader(GitHubGateway gateway, string prefix, string token)
    {
        private readonly Dictionary<string, GitTree> trees = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> roots = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Sha, string Path), RuleArtifact> results = new();
        private long remaining = 6 * 1024 * 1024;
        private int treeEntries;

        public async Task<RuleArtifact> ReadAsync(string commit, string path, CancellationToken cancellationToken)
        {
            if (results.TryGetValue((commit, path), out var known))
            {
                return known;
            }

            var result = await ReadCoreAsync(commit, path, cancellationToken);
            results.Add((commit, path), result);
            return result;
        }

        private async Task<RuleArtifact> ReadCoreAsync(string commit, string path, CancellationToken cancellationToken)
        {
            if (!IntentValidation.CanonicalPath(path) || path.Count(character => character == '/') > 15 || trees.Count >= 160)
            {
                return new RuleArtifact(ArtifactState.Unavailable);
            }

            ValidateSha(commit);
            if (!roots.TryGetValue(commit, out var tree))
            {
                var result = await gateway.GetAsync<GitCommit>($"{prefix}/git/commits/{commit}", token, cancellationToken);
                tree = result.Tree.Sha;
                roots[commit] = tree;
            }

            var parts = path.Split('/');
            for (var index = 0; index < parts.Length; index++)
            {
                ValidateSha(tree);
                if (!trees.TryGetValue(tree, out var contents))
                {
                    if (trees.Count >= 160)
                    {
                        return new RuleArtifact(ArtifactState.Unavailable);
                    }

                    contents = await gateway.GetAsync<GitTree>($"{prefix}/git/trees/{tree}", token, cancellationToken);
                    treeEntries += contents.Tree.Count;
                    if (treeEntries > 20_000)
                    {
                        return new RuleArtifact(ArtifactState.Unavailable);
                    }
                    trees[tree] = contents;
                }

                var entry = contents.Tree.SingleOrDefault(item => item.Path == parts[index]);
                if (entry is null)
                {
                    return new RuleArtifact(contents.Truncated ? ArtifactState.Unavailable : ArtifactState.Missing);
                }

                if (index != parts.Length - 1 && entry.Type == "tree")
                {
                    tree = entry.Sha;
                    continue;
                }

                if (index != parts.Length - 1 || entry.Type != "blob" || entry.Mode is not ("100644" or "100755") ||
                    entry.Size is not int size || size < 0 || size > 256 * 1024 || size > remaining)
                {
                    return new RuleArtifact(ArtifactState.Unavailable);
                }

                remaining -= size;
                ValidateSha(entry.Sha);
                var blob = await gateway.GetAsync<GitBlob>($"{prefix}/git/blobs/{entry.Sha}", token, cancellationToken);
                var text = Decode(blob, entry.Sha, size, stripBom: false);
                return text is null || text.Contains("PRIVATE KEY-----", StringComparison.Ordinal)
                    ? new RuleArtifact(ArtifactState.Unavailable) : new RuleArtifact(ArtifactState.Present, text);
            }

            return new RuleArtifact(ArtifactState.Unavailable);
        }
    }

    private sealed record IntentPull(int Number, string State, bool Draft, PullRef Base, PullRef Head,
        [property: JsonPropertyName("changed_files")] int? ChangedFiles);
    private sealed record GitComparison([property: JsonPropertyName("merge_base_commit")] GitObject MergeBase, ChangedFile[]? Files);
    private sealed record ChangedFile(string Filename, string Status,
        [property: JsonPropertyName("previous_filename")] string? PreviousFilename, string? Patch);
    private sealed record IntentWorkflowPage([property: JsonPropertyName("workflow_runs")] IntentWorkflowRun[] WorkflowRuns);
    private sealed record IntentWorkflowRun(long Id, string Path, string Event, string Status, string? Conclusion,
        Account? Repository, [property: JsonPropertyName("head_branch")] string HeadBranch,
        [property: JsonPropertyName("workflow_id")] long WorkflowId,
        [property: JsonPropertyName("head_sha")] string HeadSha,
        [property: JsonPropertyName("head_repository")] Account? HeadRepository,
        [property: JsonPropertyName("run_attempt")] int Attempt,
        [property: JsonPropertyName("updated_at")] DateTimeOffset UpdatedAt);
    private sealed record IntentJobPage(IntentTestJob[] Jobs);
    private sealed record IntentTestJob(long Id, string Name, string Status, string? Conclusion, string[] Labels,
        [property: JsonPropertyName("head_sha")] string HeadSha,
        [property: JsonPropertyName("runner_group_name")] string? RunnerGroup);
}
