using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;

namespace DevShield.Infrastructure.GitHub;

public sealed partial class GitHubGateway : IIntentDiscovery
{
    private sealed record BranchEntry(string Name);
    private sealed record WorkflowPage(WorkflowOption[] Workflows);

    public async Task<IntentOptions> OptionsAsync(IntentRepository repo, CancellationToken token)
    {
        var access = await IssueScanTokenAsync(repo.Installation, repo.Repository, token);
        var remote = await GetAsync<RepositoryItem>($"repositories/{repo.Repository}", access, token);
        if (remote.Id != repo.Repository || !remote.FullName.Equals(repo.FullName, StringComparison.OrdinalIgnoreCase))
            throw new GitHubAuthorizationException();
        var prefix = IntentPrefix(remote.FullName);
        var notes = new List<string>();
        var branches = new List<string>();
        for (var page = 1; page <= 5; page++)
        {
            using var response = await SendAsync(HttpMethod.Get, ApiUrl($"{prefix}/branches?per_page=100&page={page}"), access, null, token);
            branches.AddRange((await ReadAsync<BranchEntry[]>(response, token)).Select(b => b.Name));
            if (!HasNextPage(response)) break;
            if (page == 5) notes.Add("Only the first 500 branches are shown.");
        }

        var pulls = await OpenPullsAsync(repo.Installation, repo.Repository, token);
        var workflows = new List<WorkflowOption>();
        try
        {
            var actions = await IssueIntentTokenAsync(repo.Installation, repo.Repository, token);
            for (var page = 1; page <= 3; page++)
            {
                using var response = await SendAsync(HttpMethod.Get, ApiUrl($"{prefix}/actions/workflows?per_page=100&page={page}"), actions, null, token);
                workflows.AddRange((await ReadAsync<WorkflowPage>(response, token)).Workflows);
                if (!HasNextPage(response)) break;
                if (page == 3) notes.Add("Only the first 300 workflows are shown.");
            }
        }
        catch (Exception e) when (e is GitHubAuthorizationException or GitHubUnavailableException)
        {
            notes.Add("Workflow discovery is incomplete. Check Actions read access or retry later.");
        }
        return new(remote.FullName, remote.DefaultBranch, branches.ToArray(), pulls.Select(p =>
            new IntentPullOption(p.Number, p.Title, p.Author, p.SourceBranch, p.BaseBranch,
                p.Draft ? "draft" : p.State, Eligible(p, repo), p.HeadSha)).ToArray(), workflows.ToArray(), notes.ToArray());
    }

    internal static bool Eligible(GitHubPullInfo p, IntentRepository repo) =>
        p.State == "open" && !p.Draft && p.HeadRepositoryId == repo.Repository && !string.IsNullOrWhiteSpace(p.BaseBranch);

    private async Task<string> ResolveBranchAsync(string prefix, string access, string branch, CancellationToken token)
    {
        if (!IntentValidation.CanonicalPath(branch) || branch.Length > 255 || branch.Contains("..", StringComparison.Ordinal))
            throw new IntentValidationException("Select a valid branch.");
        var path = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
        var result = await GetAsync<GitRef>($"{prefix}/git/ref/heads/{path}", access, token);
        ValidateSha(result.Object.Sha);
        return result.Object.Sha;
    }

    public async Task<IntentTree> TreeAsync(IntentRepository repo, string branch, CancellationToken token)
    {
        var access = await IssueScanTokenAsync(repo.Installation, repo.Repository, token);
        var prefix = IntentPrefix(repo.FullName);
        var sha = await ResolveBranchAsync(prefix, access, branch, token);
        var commit = await GetAsync<GitCommit>($"{prefix}/git/commits/{sha}", access, token);
        ValidateSha(commit.Tree.Sha);
        var tree = await GetAsync<GitTree>($"{prefix}/git/trees/{commit.Tree.Sha}?recursive=1", access, token);
        var limits = new ScanLimits();
        var files = tree.Tree.Where(e => e.Type == "blob" && e.Mode is "100644" or "100755" &&
            IntentValidation.CanonicalPath(e.Path)).Take(10001).ToList();
        var warnings = new List<string>();
        if (tree.Truncated || files.Count > 10000)
            warnings.Add("Partial file list. The GitHub tree or 10,000 file limit was reached. Glob previews may omit matches.");
        var paths = files.Take(10000).Select(e => e.Path).Order(StringComparer.Ordinal).ToArray();
        var candidates = paths.Where(p => ScanFileSelection.Kind(p, limits) == "OpenApi" &&
            !p.Contains("secret", StringComparison.OrdinalIgnoreCase) && !p.Contains("credential", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length > 10) warnings.Add("Only the first ten OpenAPI documents were checked.");
        var reader = new IntentArtifactReader(this, prefix, access);
        var contracts = new List<ContractOption>();
        foreach (var path in candidates.Take(10))
        {
            var artifact = await reader.ReadAsync(sha, path, token);
            var endpoints = Operations(path, artifact, token);
            if (endpoints.Length == 0) warnings.Add($"No supported operations could be read from {path}.");
            contracts.AddRange(endpoints);
        }
        if (contracts.Count > 200) warnings.Add("Only the first 200 supported operations are shown.");
        return new(sha, paths, contracts.Take(200).ToArray(), warnings.ToArray());
    }

    private static ContractOption[] Operations(string path, RuleArtifact artifact, CancellationToken token)
    {
        if (artifact.Text is not { } text) return [];
        var graph = new ScanGraphBuilder(new ScanLimits());
        new OpenApiIndexer().Index(new(path, "", 0, "OpenApi", text.TrimStart('\uFEFF')), graph, token);
        return graph.Endpoints.Where(e => e.Route.Length <= 500).OrderBy(e => e.Route, StringComparer.Ordinal)
            .ThenBy(e => e.Method, StringComparer.Ordinal).Select(e => new ContractOption(path, e.Method, e.Route)).ToArray();
    }

    private async Task<(WorkflowOption Workflow, string Hash)> RecipeAsync(string prefix, string access,
        IntentArtifactReader reader, long id, string sha, CancellationToken token)
    {
        if (id <= 0) throw new IntentValidationException("Select a workflow.");
        var workflow = await GetAsync<WorkflowOption>($"{prefix}/actions/workflows/{id}", access, token);
        if (workflow.Id != id || workflow.State != "active" || !workflow.Path.StartsWith(".github/workflows/", StringComparison.Ordinal)
            || workflow.Path.Split('/').Length != 3 || Path.GetExtension(workflow.Path) is not (".yml" or ".yaml"))
            throw new IntentValidationException("Choose an active repository workflow.");
        var recipe = await reader.ReadAsync(sha, workflow.Path, token);
        if (recipe.Text is null) throw new IntentValidationException("Workflow is unavailable at the selected base.");
        if (!DevShield.Analysis.IntentLock.RecipeTrust.Supported(recipe.Text))
            throw new IntentValidationException("Use an inline workflow with external actions pinned to full commit SHAs. Local actions and YAML aliases are unsupported.");
        return (workflow, RecipeHash(recipe.Text));
    }

    public async Task<WorkflowBaseline> WorkflowAsync(IntentRepository repo, string branch, long workflowId, CancellationToken token)
    {
        var access = await IssueIntentTokenAsync(repo.Installation, repo.Repository, token);
        var prefix = IntentPrefix(repo.FullName);
        var sha = await ResolveBranchAsync(prefix, access, branch, token);
        var reader = new IntentArtifactReader(this, prefix, access);
        var (workflow, hash) = await RecipeAsync(prefix, access, reader, workflowId, sha, token);
        var recent = await GetAsync<IntentWorkflowPage>($"{prefix}/actions/workflows/{workflowId}/runs?per_page=30", access, token);
        foreach (var run in recent.WorkflowRuns.Where(r => r.WorkflowId == workflowId && r.Attempt > 0 &&
            r.Status == "completed" && r.HeadRepository?.Id == repo.Repository && r.Event is "push" or "workflow_dispatch" &&
            (r.Path == workflow.Path || r.Path.StartsWith(workflow.Path + "@", StringComparison.Ordinal))).Take(4))
        {
            var observed = await reader.ReadAsync(run.HeadSha, workflow.Path, token);
            if (observed.Text is null || !MatchesRecipe(hash, observed)) continue;
            var url = $"{prefix}/actions/runs/{run.Id}";
            var jobs = await GetAsync<IntentJobPage>($"{url}/attempts/{run.Attempt}/jobs?per_page=100", access, token);
            var names = jobs.Jobs.Where(j => j.HeadSha == run.HeadSha && j.Status == "completed" &&
                j.RunnerGroup == "GitHub Actions" && j.Labels.Any(HostedRunnerLabels.Contains) &&
                !j.Labels.Contains("self-hosted", StringComparer.OrdinalIgnoreCase) && !j.Name.Contains('|'))
                .Select(j => j.Name).Distinct().ToArray();
            if (names.Length == 0) continue;
            var artifacts = await GetAsync<ArtifactPage>($"{url}/artifacts?per_page=100", access, token);
            var suffix = $"-{run.Attempt}";
            var prefixes = artifacts.Artifacts.Where(a => !a.Expired && a.Digest is not null &&
                a.Size is > 0 and <= RegressionArtifactReader.MaxArchiveBytes && a.Workflow is { } w &&
                w.Id == run.Id && w.RepositoryId == repo.Repository && w.HeadRepositoryId == repo.Repository &&
                w.HeadSha == run.HeadSha && a.Name.EndsWith(suffix, StringComparison.Ordinal))
                .Select(a => a.Name[..^suffix.Length]).Where(n => n.Length is > 0 and <= 80 &&
                    n.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')).Distinct().ToArray();
            return new(sha, hash, names, prefixes, run.Id, jobs.Jobs.Length == 100 || artifacts.Artifacts.Length == 100
                ? "Showing up to 100 jobs and artifacts." : null);
        }
        return new(sha, hash, [], [], null, "Not verified. No supported recent hosted job matched this recipe.");
    }

    public async Task ValidateBaselineAsync(IntentRepository repo, string sha, IntentDefinition definition, CancellationToken token)
    {
        var tests = (definition.RequiredTests ?? []).Concat((definition.BehaviourAssertions ?? [])
            .Where(a => a.Assertion == "test").Select(a => a.Test!)).Distinct().ToArray();
        var contracts = definition.ProtectedContracts ?? [];
        if (tests.Length == 0 && contracts.Length == 0) return;
        var prefix = IntentPrefix(repo.FullName);
        var access = await IssueIntentTokenAsync(repo.Installation, repo.Repository, token, tests.Length > 0);
        var reader = new IntentArtifactReader(this, prefix, access);
        foreach (var group in tests.GroupBy(t => t.WorkflowId))
        {
            var (workflow, hash) = await RecipeAsync(prefix, access, reader, group.Key, sha, token);
            if (group.Any(t => t.WorkflowPath != workflow.Path || !hash.Equals(t.RecipeSha256, StringComparison.OrdinalIgnoreCase)))
                throw new IntentConflictException("The baseline workflow changed. Review and select its recipe again.");
        }
        foreach (var group in contracts.GroupBy(c => c.Path!))
        {
            var available = Operations(group.Key, await reader.ReadAsync(sha, group.Key, token), token);
            if (group.Any(c => !available.Any(e => e.Method == c.Method && e.Route == c.Selector)))
                throw new IntentConflictException("A protected operation is unavailable at the current PR base. Review the contract.");
        }
    }
}
