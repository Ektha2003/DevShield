using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Scanning;
using DevShield.Domain;
using DevShield.Infrastructure;
using DevShield.Infrastructure.CodeRipple;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevShield.IntegrationTests;

public sealed class CodeRippleIntegrationTests
{
    [PostgreSqlFact]
    public async Task PersistsBreakingContractAndCrossRepositoryPathsWithoutExposingHiddenConsumers()
    {
        var connection = await PostgreSqlFoundationTests.CreateIsolatedSchemaAsync();
        await using var database = PostgreSqlFoundationTests.CreateContext(connection);
        await database.Database.MigrateAsync();
        var workspace = new Workspace { Name = "Ripple fixture" };
        var owner = new User { GitHubUserId = 1701, Login = "owner" };
        var developer = new User { GitHubUserId = 1702, Login = "developer" };
        var installation = new GitHubInstallation
        {
            WorkspaceId = workspace.Id, GitHubInstallationId = 1801, GitHubAccountId = owner.GitHubUserId,
            AccountLogin = "owner"
        };
        var provider = Repo(workspace, installation, 1901, "fixture/provider");
        var consumer = Repo(workspace, installation, 1902, "fixture/consumer");
        var pull = new PullRequest
        {
            WorkspaceId = workspace.Id, RepositoryId = provider.Id, Number = 1, Title = "Remove legacy",
            BaseSha = new string('a', 40), HeadSha = new string('b', 40), BaseBranch = "main"
        };
        var baseline = Snapshot(workspace, provider, new string('c', 40));
        var head = Snapshot(workspace, provider, pull.HeadSha);
        var client = Snapshot(workspace, consumer, new string('d', 40));
        var removedEndpoint = Node(baseline, "endpoint", "ApiEndpoint", "GET /legacy", "openapi.json");
        var call = Node(client, "call", "HttpCall", "GET /legacy", "src/client.ts");
        var component = Node(client, "view", "ReactComponent", "Checkout", "src/Checkout.tsx");
        var screen = Node(client, "screen", "File", "src/Page.tsx", "src/Page.tsx");
        var unrelated = Node(client, "unrelated", "ReactComponent", "Admin", "src/Admin.tsx");
        database.AddRange(workspace, owner, developer, installation, provider, consumer, pull,
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = owner.Id, Role = WorkspaceRole.Owner },
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = developer.Id, Role = WorkspaceRole.Developer },
            new RepositoryGrant { WorkspaceId = workspace.Id, RepositoryId = provider.Id, UserId = developer.Id },
            baseline, head, client, removedEndpoint, call, component, screen, unrelated,
            Contract(baseline), Contract(head), Edge(client, component, call, "CallsApi"), Edge(client, screen, component, "Imports"));
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        await using var serviceProvider = new ServiceCollection().AddDevShieldPersistence(connection).BuildServiceProvider();
        await using var serviceScope = serviceProvider.CreateAsyncScope();
        var catalog = serviceScope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();
        var mappings = new ConsumerMappingService(database, catalog, TimeProvider.System);
        var mappingRequest = new WriteConsumerMapping(consumer.Id, "get", "/legacy/", null);
        Assert.Null(await mappings.CreateAsync(developer.Id, workspace.Id, provider.Id, mappingRequest, default));
        var view = (await mappings.CreateAsync(owner.Id, workspace.Id, provider.Id, mappingRequest, default))!;
        Assert.Equal("GET", view.Method);
        Assert.Equal("/legacy", view.Route);
        Assert.Empty((await mappings.ListAsync(developer.Id, workspace.Id, provider.Id, default))!);

        var queue = new RippleQueue(database, catalog, mappings, TimeProvider.System);
        var queued = (await queue.QueueAsync(owner.Id, workspace.Id, pull.Id, new RippleRequest(4), default))!;
        var duplicate = (await queue.QueueAsync(owner.Id, workspace.Id, pull.Id, new RippleRequest(4), default))!;
        Assert.Equal(queued.Id, duplicate.Id);
        var git = new ContractFixture();
        var engine = new RippleEngine(new RippleSnapshotReader(database, git, git, new ScanLimits(),
            new TypeScriptIndexer(null)), git);
        var processor = new RippleProcessor(database, git, engine, catalog, TimeProvider.System, NullLogger<RippleProcessor>.Instance);
        Assert.Equal(queued.Id, Assert.Single(await processor.DueAsync(default)));
        await processor.ProcessAsync(queued.Id, default);

        var query = new RippleQueries(database, catalog);
        var changes = (await query.ApiAsync(owner.Id, workspace.Id, queued.Id, default))!;
        Assert.Contains(changes.Changes, item => item is { Kind: "EndpointRemoved", Compatibility: ApiCompatibility.Breaking });
        var graph = (await query.GraphAsync(owner.Id, workspace.Id, queued.Id, default))!.Graph;
        Assert.Contains(graph.Nodes, item => item.RepositoryId == consumer.Id && item.Label == "Checkout");
        Assert.DoesNotContain(graph.Nodes, item => item.Label == "Admin");
        Assert.Contains(graph.Paths, path => path.Distance == 3 && path.Steps.Any(step => step.Kind == "ConsumesApi"));
        Assert.DoesNotContain((await query.GraphAsync(developer.Id, workspace.Id, queued.Id, default))!.Graph.Nodes,
            item => item.RepositoryId == consumer.Id);
        Assert.Null(await query.SummaryAsync(owner.Id, Guid.NewGuid(), queued.Id, default));
        Assert.Contains(await database.AnalysisFindings.AsNoTracking().Where(item => item.Engine == "CodeRipple").ToListAsync(),
            finding => finding is { RuleKey: "api:EndpointRemoved", Confidence: FindingConfidence.Confirmed });

        Assert.True(await mappings.RemoveAsync(owner.Id, workspace.Id, view.Id, default));
        Assert.Empty((await mappings.ListAsync(owner.Id, workspace.Id, provider.Id, default))!);
    }

    private static Repository Repo(Workspace workspace, GitHubInstallation installation, long id, string name) => new()
    {
        WorkspaceId = workspace.Id, GitHubInstallationId = installation.Id, GitHubRepositoryId = id,
        FullName = name, DefaultBranch = "main", Status = RepositoryStatus.Connected
    };

    private static RepositoryScan Snapshot(Workspace workspace, Repository repo, string sha) => new()
    {
        WorkspaceId = workspace.Id, RepositoryId = repo.Id, CommitSha = sha, AnalyzerVersion = "fixture",
        Status = ScanStatus.Completed
    };

    private static DependencyNode Node(RepositoryScan scan, string key, string kind, string label, string path) => new()
    {
        WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id, NodeKey = key,
        Kind = kind, Label = label, Path = path
    };

    private static DependencyEdge Edge(RepositoryScan scan, DependencyNode source, DependencyNode target, string kind) => new()
    {
        WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
        SourceNodeId = source.Id, TargetNodeId = target.Id, Kind = kind, EvidenceKind = "Static"
    };

    private static ApiContract Contract(RepositoryScan scan) => new()
    {
        WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
        Format = "JSON", Path = "openapi.json", ContentHash = "fixture"
    };

    private sealed class ContractFixture : ICodeRippleSource, IRepositoryScanSource, IIntentGitHubSource
    {
        public Task<IntentWork> CompareAsync(long installationId, long repositoryId, string fullName, int number,
            string targetBase, string head, string? targetBranch, CancellationToken cancellationToken) =>
            Task.FromResult(new IntentWork(new string('c', 40), targetBase, head,
                [new ChangedPath("openapi.json", null, "modified", null)], true, null));

        public Task<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>> ReadPairsAsync(long installation, long repository,
            string fullName, IntentWork comparison, IReadOnlyList<RippleArtifactPair> paths, CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<RippleArtifactPair, CheckedFile>>(paths.ToDictionary(pair => pair, _ =>
                new CheckedFile(new(ArtifactState.Present, """{"openapi":"3.0.3","paths":{"/legacy":{"get":{"responses":{"200":{}}}}}}"""),
                    new(ArtifactState.Present, """{"openapi":"3.0.3","paths":{}}"""))));

        public Task<PinnedRepository> PinRevisionAsync(long installation, long repository, string commit, CancellationToken token) =>
            throw new InvalidOperationException("An exact provider snapshot should be reused.");

        public Task<PinnedRepository> PinAsync(long installation, long repository, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<SourceSnapshot> ReadAsync(long installation, PinnedRepository pin, ScanLimits limits,
            CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<IntentEvaluation> FetchEvidenceAsync(long installationId, long repositoryId, string fullName,
            IntentWork work, IntentInputs inputs, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
