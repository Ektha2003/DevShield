using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure;
using DevShield.Infrastructure.IntentLock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevShield.IntegrationTests;

public sealed class IntentLockIntegrationTests
{
    private sealed class Approval : IIntentApproval
    {
        public Task<GitHubPullInfo> ReviewAsync(Guid user, Guid workspace, Guid repository, int number,
            string branch, IntentDefinition? definition, CancellationToken token) =>
            Task.FromResult(new GitHubPullInfo(number, "Checkout", "open", 701, new string('a', 40), new string('b', 40), branch));
    }

    [PostgreSqlFact]
    public async Task VersionsAndApprovesIntentPersistsFindingAndAuditsHeadBoundOverride()
    {
        var connection = await PostgreSqlFoundationTests.CreateIsolatedSchemaAsync();
        await using var database = PostgreSqlFoundationTests.CreateContext(connection);
        await database.Database.MigrateAsync();
        var workspace = new Workspace { Name = "Intent fixture" };
        var owner = new User { GitHubUserId = 901, Login = "reviewer" };
        var author = new User { GitHubUserId = 902, Login = "developer" };
        var install = new GitHubInstallation
        {
            WorkspaceId = workspace.Id, GitHubInstallationId = 801, GitHubAccountId = 901, AccountLogin = "reviewer"
        };
        var repository = new Repository
        {
            WorkspaceId = workspace.Id, GitHubInstallationId = install.Id, GitHubRepositoryId = 701,
            FullName = "fixture/intent", DefaultBranch = "main", Status = RepositoryStatus.Connected
        };
        var pull = new PullRequest
        {
            WorkspaceId = workspace.Id, RepositoryId = repository.Id, Number = 1, Title = "Checkout",
            BaseSha = new string('a', 40), HeadSha = new string('b', 40), BaseBranch = "main"
        };
        database.AddRange(workspace, owner, author, install, repository, pull,
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = owner.Id, Role = WorkspaceRole.Owner },
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = author.Id, Role = WorkspaceRole.Developer },
            new RepositoryGrant { WorkspaceId = workspace.Id, RepositoryId = repository.Id, UserId = author.Id });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        await using var container = new ServiceCollection().AddDevShieldPersistence(connection).BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();
        var queue = new IntentRunQueue(database, catalog, TimeProvider.System);
        var policies = new IntentPolicyService(database, catalog, queue, TimeProvider.System, new Approval());
        var processor = new IntentRunProcessor(database, new FixtureComparison(), new IntentEvaluator(), TimeProvider.System,
            NullLogger<IntentRunProcessor>.Instance);

        var request = new WriteIntent("Checkout", "Change the discount", "main", new IntentDefinition(["src/**"]), IssueNumber: 42);
        var initial = (await policies.WriteIntentAsync(author.Id, workspace.Id, repository.Id, null, request, default))!;
        Assert.Equal(IntentStatus.Draft, initial.Status);
        Assert.Equal(42, initial.IssueNumber);
        var unlinked = (await policies.WriteIntentAsync(author.Id, workspace.Id, repository.Id, null,
            request with { IssueNumber = null }, default))!;
        await Assert.ThrowsAsync<IntentConflictException>(() =>
            policies.ChangeStatusAsync(owner.Id, workspace.Id, unlinked.Id, IntentStatus.Active, default));
        Assert.Equal(IntentStatus.Archived, (await policies.ChangeStatusAsync(author.Id, workspace.Id,
            unlinked.Id, IntentStatus.Archived, default))!.Status);
        var linked = (await policies.LinkAsync(author.Id, workspace.Id, initial.Id, pull.Id, default))!;
        Assert.Equal(initial.IntentId, linked.IntentId);
        Assert.Equal(2, linked.Version);
        Assert.Null(await policies.ChangeStatusAsync(author.Id, workspace.Id, linked.Id, IntentStatus.Active, default));
        var approved = (await policies.ChangeStatusAsync(owner.Id, workspace.Id, linked.Id, IntentStatus.Active, default))!;
        Assert.Equal(owner.Id, approved.ApprovedBy);
        Assert.Equal(IntentStatus.Active, approved.Status);

        var proposal = (await policies.WriteIntentAsync(author.Id, workspace.Id, repository.Id, approved.Id,
            request with { Definition = new IntentDefinition(["**"]) }, default))!;
        Assert.Equal(IntentStatus.Draft, proposal.Status);
        Assert.Equal(IntentStatus.Active, (await policies.GetIntentAsync(owner.Id, workspace.Id, approved.Id, default))!.Status);
        var runId = Assert.Single(await processor.DueAsync(default));
        await processor.ProcessAsync(runId, default);
        var run = (await queue.GetAsync(author.Id, workspace.Id, runId, default))!;
        Assert.Equal("Blocked", run.Verdict);
        Assert.Equal(approved.Id, run.IntentVersionId);
        Assert.Equal(new string('c', 40), run.MergeBaseSha);
        Assert.Null(await queue.GetAsync(author.Id, Guid.NewGuid(), runId, default));

        var violation = Assert.Single((await queue.FindingsAsync(owner.Id, workspace.Id, runId, null, 10, default))!.Items);
        Assert.Equal("intent:scope", violation.RuleId);
        Assert.Equal("Confirmed", violation.DetectionStatus);
        Assert.Equal(3, violation.Line);
        Assert.Equal(pull.HeadSha, violation.HeadSha);
        Assert.Equal(run.MergeBaseSha, violation.BaseSha);
        Assert.NotNull(violation.Remediation);

        var exception = new WriteOverride("intent:scope", pull.HeadSha, "Approved wider checkout change.", "outside.cs");
        Assert.Null(await policies.WriteOverrideAsync(author.Id, workspace.Id, pull.Id, null, exception, default));
        var allowed = (await policies.WriteOverrideAsync(owner.Id, workspace.Id, pull.Id, null, exception, default))!;
        var replay = Assert.Single(await processor.DueAsync(default));
        Assert.NotEqual(runId, replay);
        await processor.ProcessAsync(replay, default);
        Assert.Equal("Passed", (await queue.GetAsync(author.Id, workspace.Id, replay, default))!.Verdict);
        var overridden = Assert.Single((await queue.FindingsAsync(owner.Id, workspace.Id, replay, null, 10, default))!.Items);
        Assert.Equal(allowed.Id, overridden.OverrideId);
        Assert.Equal("Overridden", overridden.DetectionStatus);
        Assert.Contains(await database.AuditLogs.AsNoTracking().ToListAsync(), item =>
            item.Action == "override.created" && item.ActorUserId == owner.Id && item.TargetId == allowed.Id);

        var rule = (await policies.WriteRuleAsync(owner.Id, workspace.Id, repository.Id, null,
            new WriteRule("Protected path", new IntentRuleSpec(ProtectionRuleType.ProtectedPath, "outside.cs")), default))!;
        Assert.Single((await policies.ListRulesAsync(author.Id, workspace.Id, repository.Id, default))!);
        Assert.NotNull(await policies.WriteRuleAsync(owner.Id, workspace.Id, Guid.Empty, rule.Id, null, default));
        Assert.Empty((await policies.ListRulesAsync(owner.Id, workspace.Id, repository.Id, default))!);
        await policies.ChangeStatusAsync(author.Id, workspace.Id, proposal.Id, IntentStatus.Archived, default);
        var replacement = (await policies.WriteIntentAsync(author.Id, workspace.Id, repository.Id, approved.Id,
            request, default))!;
        Assert.Equal(proposal.Version + 1, replacement.Version);
        await policies.ChangeStatusAsync(owner.Id, workspace.Id, replacement.Id, IntentStatus.Active, default);
        Assert.Equal(IntentStatus.Superseded, (await policies.GetIntentAsync(author.Id, workspace.Id, approved.Id, default))!.Status);
        await policies.ChangeStatusAsync(owner.Id, workspace.Id, replacement.Id, IntentStatus.Completed, default);
        Assert.Equal(IntentStatus.Archived, (await policies.ChangeStatusAsync(owner.Id, workspace.Id,
            replacement.Id, IntentStatus.Archived, default))!.Status);
    }

    private sealed class FixtureComparison : IIntentGitHubSource
    {
        public Task<IntentWork> CompareAsync(long installationId, long repositoryId, string fullName, int number,
            string targetBase, string head, string? targetBranch, CancellationToken cancellationToken)
        {
            Assert.Equal("main", targetBranch);
            return Task.FromResult(new IntentWork(new string('c', 40), targetBase, head,
                [new ChangedPath("outside.cs", null, "added", "@@ -0,0 +3 @@\n+fixture")], true, null));
        }

        public Task<IntentEvaluation> FetchEvidenceAsync(long installationId, long repositoryId, string fullName,
            IntentWork work, IntentInputs inputs, CancellationToken cancellationToken) =>
            Task.FromResult(new IntentEvaluation(work, inputs, new Dictionary<string, CheckedFile>(),
                new Dictionary<TestSelector, TestProof>()));
    }
}
