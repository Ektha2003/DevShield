using System.Text;
using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.Scanning;
using DevShield.Domain;
using DevShield.Infrastructure;
using DevShield.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevShield.IntegrationTests;

public sealed class RepositoryScanTests
{
    [PostgreSqlFact]
    public async Task QueuesIndexesAndPersistsControlledRepositoryAtOnePinnedCommit()
    {
        var connection = await PostgreSqlFoundationTests.CreateIsolatedSchemaAsync();
        await using var database = PostgreSqlFoundationTests.CreateContext(connection);
        await database.Database.MigrateAsync();
        var user = new User { GitHubUserId = 101, Login = "fixture-owner" };
        var workspace = new Workspace { Name = "Scanner workspace" };
        var installation = new GitHubInstallation
        {
            WorkspaceId = workspace.Id, GitHubInstallationId = 201, GitHubAccountId = 101, AccountLogin = "fixture"
        };
        var repository = new Repository
        {
            WorkspaceId = workspace.Id, GitHubInstallationId = installation.Id, GitHubRepositoryId = 301,
            FullName = "fixture/shop", DefaultBranch = "main", Status = RepositoryStatus.Connected
        };
        database.AddRange(user, workspace, installation, repository,
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = user.Id, Role = WorkspaceRole.Owner });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        await using var serviceProvider = new ServiceCollection().AddDevShieldPersistence(connection).BuildServiceProvider();
        await using var catalogScope = serviceProvider.CreateAsyncScope();
        var catalog = catalogScope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();
        var notifications = new ProgressRecorder();
        var source = new FixtureSource(ReadFixture());
        var scanner = new RepositoryScanner(database, catalog, source, notifications, new ScanLimits(),
            new TypeScriptIndexer(null), TimeProvider.System, NullLogger<RepositoryScanner>.Instance);

        Assert.Null(await scanner.QueueAsync(Guid.NewGuid(), workspace.Id, repository.Id, default));
        Assert.Equal(0, source.Pins);
        var first = (await scanner.QueueAsync(user.Id, workspace.Id, repository.Id, default))!;
        var repeat = (await scanner.QueueAsync(user.Id, workspace.Id, repository.Id, default))!;
        Assert.Equal(first.Id, repeat.Id);
        Assert.Equal(ScanStatus.Queued, first.Status);
        Assert.Equal(first.Id, Assert.Single(await scanner.GetDueAsync(default)));
        await scanner.ProcessAsync(first.Id, default);
        await scanner.ProcessAsync(first.Id, default);
        Assert.Equal(1, source.Reads);

        var queries = new ScanQueryService(database);
        var finished = (await queries.FindAsync(workspace.Id, repository.Id, first.Id, default))!;
        Assert.Equal(new string('a', 40), finished.CommitSha);
        Assert.Equal(ScanStatus.Partial, finished.Status);
        Assert.Contains("typescript-dynamic-api-call", finished.CoverageJson);
        Assert.DoesNotContain("typescript-tool", finished.CoverageJson);
        Assert.Equal(new[] { 5, 45, 75, 100 }, notifications.Progress);
        Assert.Null(await queries.FindAsync(Guid.NewGuid(), repository.Id, first.Id, default));
        var files = await queries.FilesAsync(workspace.Id, repository.Id, first.Id, null, 25, default);
        Assert.Contains(files.Items, row => row.Kind == "Solution");
        Assert.Contains(files.Items, row => row.Kind == "PackageManifest");
        var symbols = await queries.SymbolsAsync(workspace.Id, repository.Id, first.Id, null, 100, default);
        Assert.Contains(symbols.Items, row => row.Kind == "ReactComponent");
        Assert.Contains(symbols.Items, row => row.Kind == "MigrationOperation");
        var endpoints = await queries.EndpointsAsync(workspace.Id, repository.Id, first.Id, null, 100, default);
        Assert.Contains(endpoints.Items, row => row.Route == "/api/Orders/list");
        Assert.Contains(endpoints.Items, row => row.Route == "/api/health" && row.EvidenceKind == "Contract");
        Assert.Contains(endpoints.Items, row => row.Route == "/api/orders" && row.Method == "POST");
        var graph = (await queries.GraphAsync(workspace.Id, repository.Id, first.Id, null, 3, 100, default))!;
        Assert.Contains(graph.Edges, edge => edge.Kind == "Imports");
        Assert.Contains(graph.Edges, edge => edge.Kind == "Calls" && edge.EvidenceKind == "Semantic");
        Assert.Contains(graph.Edges, edge => edge.Kind == "ConsumesApi" && edge.EvidenceKind == "Static");
        Assert.Contains(graph.Nodes, node => node.Kind == "HttpCall" && node.Label == "GET /api/Orders/list");
        Assert.Contains(graph.Nodes, node => node.Kind == "ExternalApiConsumer" && node.Label == "https://example.com");
        Assert.DoesNotContain(graph.Nodes, node => node.Label?.Contains("fixture=omit", StringComparison.Ordinal) == true);
        var endpoint = Assert.Single(graph.Nodes, node => node.Kind == "ApiEndpoint" && node.Label == "GET /api/Orders/list");
        var impact = (await queries.GraphAsync(workspace.Id, repository.Id, first.Id, endpoint.Id, 2, 20, default))!;
        Assert.Contains(impact.Nodes, node => node.Kind == "ReactComponent");

        var nextScanner = new RepositoryScanner(database, catalog, new FixtureSource([], new string('c', 40)),
            notifications, new ScanLimits(), new TypeScriptIndexer(null), TimeProvider.System, NullLogger<RepositoryScanner>.Instance);
        var next = (await nextScanner.QueueAsync(user.Id, workspace.Id, repository.Id, default))!;
        await database.Repositories.Where(row => row.Id == repository.Id).ExecuteUpdateAsync(update =>
            update.SetProperty(row => row.Status, RepositoryStatus.Disconnected));
        await nextScanner.ProcessAsync(next.Id, default);
        Assert.Equal(ScanStatus.Cancelled, (await queries.FindAsync(workspace.Id, repository.Id, next.Id, default))!.Status);
    }

    private static IReadOnlyList<ScanSourceFile> ReadFixture()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "tests", "Fixtures", "RepositoryScanning")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var root = Path.Combine(folder.FullName, "tests", "Fixtures", "RepositoryScanning");
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file =>
        {
            var path = Path.GetRelativePath(root, file).Replace('\\', '/');
            var text = File.ReadAllText(file);
            return new ScanSourceFile(path, new string('d', 40), Encoding.UTF8.GetByteCount(text),
                ScanFileSelection.Kind(path, new ScanLimits())!, text);
        }).ToArray();
    }

    private sealed class FixtureSource(IReadOnlyList<ScanSourceFile> files, string? commit = null) : IRepositoryScanSource
    {
        public int Pins { get; private set; }
        public int Reads { get; private set; }

        public Task<PinnedRepository> PinAsync(long installation, long repository, CancellationToken cancellationToken)
        {
            Pins++;
            return Task.FromResult(new PinnedRepository(repository, "fixture", "shop", "main",
                commit ?? new string('a', 40), new string('b', 40), 10));
        }

        public Task<SourceSnapshot> ReadAsync(long installation, PinnedRepository pin, ScanLimits limits,
            CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new SourceSnapshot(files, []));
        }
    }

    private sealed class ProgressRecorder : IScanProgressPublisher
    {
        public List<int> Progress { get; } = [];

        public Task PublishAsync(Guid userId, Guid workspaceId, Guid repositoryId, Guid scanId, int progress,
            ScanStatus status, CancellationToken cancellationToken)
        {
            Progress.Add(progress);
            return Task.CompletedTask;
        }
    }
}
