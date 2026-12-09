using System.Text.Json;
using DevShield.Analysis;
using DevShield.Analysis.Scanning;
using DevShield.Application;
using DevShield.Application.Scanning;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DevShield.Infrastructure.Scanning;

public sealed class RepositoryScanner(ApplicationDbContext database, IRepositoryCatalogService catalog,
    IRepositoryScanSource source, IScanProgressPublisher notifications, ScanLimits limits,
    TypeScriptIndexer typeScript, TimeProvider time, ILogger<RepositoryScanner> logger)
{
    private const int MaxAttempts = 4;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ScanSummary?> QueueAsync(Guid user, Guid workspace, Guid repository, CancellationToken token)
    {
        if (await catalog.FindAsync(user, workspace, repository, token) is null ||
            await GetProviderAsync(workspace, repository, token) is not { } provider)
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(limits.MaxSeconds, 30)));
        PinnedRepository pin;
        try
        {
            pin = await source.PinAsync(provider.InstallationId, provider.RepositoryId, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new GitHubUnavailableException("Repository pinning timed out.");
        }

        if (pin.Id != provider.RepositoryId)
        {
            throw new GitHubAuthorizationException();
        }

        var version = "index-v1-" + AnalysisInputFingerprint.Compute([JsonSerializer.Serialize(limits, Json)])[..16];
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, $"scan-queue:{repository}", token);
        if (await catalog.FindAsync(user, workspace, repository, token) is null ||
            await GetProviderAsync(workspace, repository, token) != provider)
        {
            return null;
        }

        var scan = await database.RepositoryScans.SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository && item.CommitSha == pin.CommitSha && item.AnalyzerVersion == version, token);
        if (scan is null)
        {
            scan = new RepositoryScan
            {
                WorkspaceId = workspace, RepositoryId = repository, CommitSha = pin.CommitSha, TreeSha = pin.TreeSha,
                RepositoryOwner = pin.Owner, RepositoryName = pin.Name, DefaultBranch = pin.Branch,
                RepositorySizeKiB = pin.SizeKiB, AnalyzerVersion = version, RequestedByUserId = user
            };
            database.RepositoryScans.Add(scan);
            await database.SaveChangesAsync(token);
        }
        else if (scan.Status is ScanStatus.Failed or ScanStatus.Cancelled)
        {
            scan.RequestedByUserId = user;
            scan.Status = ScanStatus.Queued;
            scan.Progress = 0;
            scan.Attempts = 0;
            scan.StartedAtUtc = null;
            scan.FinishedAtUtc = null;
            scan.CoverageJson = null;
            scan.RetryAtUtc = null;
            await database.SaveChangesAsync(token);
        }

        await transaction.CommitAsync(token);
        return ScanQueryService.Summarize(scan);
    }

    public Task<List<Guid>> GetDueAsync(CancellationToken token)
    {
        var now = time.GetUtcNow();
        return database.RepositoryScans.AsNoTracking().Where(scan => scan.RequestedByUserId != null &&
            ((scan.Status == ScanStatus.Queued && (scan.RetryAtUtc == null || scan.RetryAtUtc <= now)) ||
                (scan.Status == ScanStatus.Running && scan.LeaseUntilUtc <= now)))
            .OrderBy(scan => scan.CreatedAtUtc).ThenBy(scan => scan.Id).Take(4).Select(scan => scan.Id).ToListAsync(token);
    }

    public async Task ProcessAsync(Guid scanId, CancellationToken stoppingToken)
    {
        var now = time.GetUtcNow();
        var lease = Guid.NewGuid();
        var claimed = await database.RepositoryScans.Where(scan => scan.Id == scanId &&
            ((scan.Status == ScanStatus.Queued && (scan.RetryAtUtc == null || scan.RetryAtUtc <= now)) ||
                (scan.Status == ScanStatus.Running && scan.LeaseUntilUtc <= now)))
            .ExecuteUpdateAsync(update => update.SetProperty(scan => scan.Status, ScanStatus.Running)
                .SetProperty(scan => scan.LeaseId, lease)
                .SetProperty(scan => scan.LeaseUntilUtc, now.AddSeconds(limits.MaxSeconds + 90))
                .SetProperty(scan => scan.StartedAtUtc, now)
                .SetProperty(scan => scan.Progress, 5)
                .SetProperty(scan => scan.Attempts, scan => scan.Attempts + 1)
                .SetProperty(scan => scan.UpdatedAtUtc, now), stoppingToken);
        if (claimed != 1)
        {
            return;
        }

        var scan = await database.RepositoryScans.AsNoTracking().SingleAsync(item => item.Id == scanId, stoppingToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(limits.MaxSeconds));
        var token = deadline.Token;

        SourceSnapshot snapshot = new([], []);
        ScanGraphBuilder? graph = null;
        try
        {
            if (scan.RequestedByUserId is not Guid user ||
                !await CanScanAsync(scan, user, token) ||
                await GetProviderAsync(scan.WorkspaceId, scan.RepositoryId, token) is not { } provider)
            {
                await FinishAsync(scan, lease, ScanStatus.Cancelled, ["repository-access-revoked"], stoppingToken);
                return;
            }

            if (scan.Attempts > MaxAttempts)
            {
                await FinishAsync(scan, lease, ScanStatus.Failed, ["scan-attempt-limit"], stoppingToken);
                return;
            }

            await NotifyAsync(scan, 5, ScanStatus.Running, token);
            var pin = new PinnedRepository(provider.RepositoryId, scan.RepositoryOwner!, scan.RepositoryName!,
                scan.DefaultBranch!, scan.CommitSha, scan.TreeSha!, scan.RepositorySizeKiB);
            snapshot = await source.ReadAsync(provider.InstallationId, pin, limits, token);
            await ProgressAsync(scan, lease, 45, token);
            graph = CreateGraph(snapshot, pin.FullName);
            ProjectIndexer.Index(snapshot.Files, graph, token);
            new CSharpIndexer().Index(snapshot.Files, graph, token);
            var openApi = new OpenApiIndexer();
            foreach (var file in snapshot.Files.Where(file => file.Kind == "OpenApi"))
            {
                openApi.Index(file, graph, token);
            }

            await ProgressAsync(scan, lease, 75, token);
            await typeScript.IndexAsync(snapshot.Files, graph, limits, token);
            await StoreAsync(scan, lease, snapshot, graph, token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            graph ??= CreateGraph(snapshot, scan.RepositoryName ?? "Repository");
            graph.Limitations.Add("scan-time-limit");
            await StoreAsync(scan, lease, snapshot, graph, stoppingToken);
        }
        catch (GitHubAuthorizationException)
        {
            await FinishAsync(scan, lease, ScanStatus.Cancelled, ["github-access-denied"], stoppingToken);
        }
        catch (GitHubUnavailableException exception) when (scan.Attempts < MaxAttempts)
        {
            var retryAt = time.GetUtcNow() + (exception.RetryAfter ?? TimeSpan.FromMinutes(scan.Attempts));
            await FinishAsync(scan, lease, ScanStatus.Queued, ["github-temporarily-unavailable"], stoppingToken, retryAt);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogWarning("Repository scan {ScanId} lost its lease during persistence", scan.Id);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError("Repository scan {ScanId} failed with {ErrorType}", scan.Id, exception.GetType().Name);
            await FinishAsync(scan, lease, ScanStatus.Failed, ["scan-failed"], stoppingToken);
        }
    }

    private async Task StoreAsync(RepositoryScan scan, Guid lease, SourceSnapshot snapshot, ScanGraphBuilder graph,
        CancellationToken token)
    {
        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        var current = await database.RepositoryScans.SingleOrDefaultAsync(item => item.Id == scan.Id &&
            item.LeaseId == lease && item.Status == ScanStatus.Running, token);
        if (current is null)
        {
            return;
        }

        if (scan.RequestedByUserId is not Guid requester || !await CanScanAsync(scan, requester, token))
        {
            await transaction.RollbackAsync(token);
            await FinishAsync(scan, lease, ScanStatus.Cancelled, ["repository-access-revoked"], token);
            return;
        }

        var keys = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes.Values)
        {
            Guid? symbolId = null;
            var key = AnalysisInputFingerprint.Compute([node.Key]);
            if (node.Path is not null && node.Line > 0)
            {
                var symbol = new CodeSymbol
                {
                    WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                    SymbolKey = key, Name = node.Label, Kind = node.Kind, Path = node.Path,
                    StartLine = node.Line, EvidenceKind = node.Evidence
                };
                database.CodeSymbols.Add(symbol);
                symbolId = symbol.Id;
            }

            var stored = new DependencyNode
            {
                WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                CodeSymbolId = symbolId, NodeKey = key, Kind = node.Kind, Label = node.Label, Path = node.Path
            };
            database.DependencyNodes.Add(stored);
            keys.Add(node.Key, stored.Id);
        }

        foreach (var edge in graph.Edges.GroupBy(item => (item.Source, item.Target, item.Kind))
            .Select(group => group.OrderBy(item => item.Evidence == "Semantic" ? 0 : 1).First()))
        {
            database.DependencyEdges.Add(new DependencyEdge
            {
                WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                SourceNodeId = keys[edge.Source], TargetNodeId = keys[edge.Target], Kind = edge.Kind, EvidenceKind = edge.Evidence
            });
        }

        foreach (var file in snapshot.Files.Where(file => file.Text is not null))
        {
            database.RepositoryScanFiles.Add(new RepositoryScanFile
            {
                WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                Path = file.Path, Kind = file.Kind, BlobSha = file.BlobSha, ByteCount = file.Size
            });
        }

        foreach (var endpoint in graph.Endpoints)
        {
            database.RepositoryScanEndpoints.Add(new RepositoryScanEndpoint
            {
                WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                Path = endpoint.Path, Method = endpoint.Method, Route = endpoint.Route, EvidenceKind = endpoint.Evidence
            });
        }

        foreach (var contract in graph.Contracts)
        {
            database.ApiContracts.Add(new ApiContract
            {
                WorkspaceId = scan.WorkspaceId, RepositoryId = scan.RepositoryId, RepositoryScanId = scan.Id,
                Path = contract.Path, Format = contract.Format, ContentHash = contract.Hash
            });
        }

        current.Status = graph.Limitations.Count == 0 ? ScanStatus.Completed : ScanStatus.Partial;
        current.Progress = 100;
        current.FinishedAtUtc = time.GetUtcNow();
        current.LeaseId = null;
        current.LeaseUntilUtc = null;
        current.RetryAtUtc = null;
        current.CoverageJson = Coverage(graph.Limitations, snapshot.Files.Count(file => file.Text is not null),
            graph.Nodes.Count, graph.Edges.Count);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        await NotifyAsync(scan, 100, current.Status, token);
    }

    private ScanGraphBuilder CreateGraph(SourceSnapshot snapshot, string repository)
    {
        var graph = new ScanGraphBuilder(limits);
        graph.Limitations.UnionWith(snapshot.Limitations);
        graph.Node(new IndexedNode("repo", "Repository", repository, null, 0, "Inventory"));
        var sources = snapshot.Files.Where(file => file.Text is not null).ToArray();
        var projects = sources.Where(file => file.Kind == "Project").Select(file => file.Path).ToArray();
        foreach (var project in projects)
        {
            var key = ScanGraphBuilder.Project(project);
            graph.Node(new IndexedNode(key, "Project", project, project, 0, "Inventory"));
            graph.Edge("repo", key, "Contains", "Inventory");
        }

        foreach (var file in sources)
        {
            var key = ScanGraphBuilder.File(file.Path);
            var project = CSharpIndexer.ProjectFor(file.Path, projects);
            graph.Node(new IndexedNode(key, "File", file.Path, file.Path, 0, "Inventory"));
            graph.Edge(project is null ? "repo" : ScanGraphBuilder.Project(project), key, "Contains", "Inventory");
        }

        return graph;
    }

    private async Task ProgressAsync(RepositoryScan scan, Guid lease, int progress, CancellationToken token)
    {
        var now = time.GetUtcNow();
        var affected = await database.RepositoryScans.Where(item => item.Id == scan.Id && item.LeaseId == lease)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Progress, progress)
                .SetProperty(item => item.UpdatedAtUtc, now), token);
        if (affected == 1)
        {
            await NotifyAsync(scan, progress, ScanStatus.Running, token);
        }
    }

    private async Task FinishAsync(RepositoryScan scan, Guid lease, ScanStatus status, string[] limitations,
        CancellationToken token, DateTimeOffset? retryAt = null)
    {
        var now = time.GetUtcNow();
        var progress = status == ScanStatus.Queued ? 0 : 100;
        var coverage = Coverage(limitations, 0, 0, 0);
        var affected = await database.RepositoryScans.Where(item => item.Id == scan.Id && item.LeaseId == lease)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, status)
                .SetProperty(item => item.CoverageJson, coverage).SetProperty(item => item.FinishedAtUtc,
                    status == ScanStatus.Queued ? null : now)
                .SetProperty(item => item.Progress, progress).SetProperty(item => item.RetryAtUtc, retryAt)
                .SetProperty(item => item.LeaseId, (Guid?)null).SetProperty(item => item.LeaseUntilUtc, (DateTimeOffset?)null)
                .SetProperty(item => item.UpdatedAtUtc, now), token);
        if (affected == 1)
        {
            await NotifyAsync(scan, progress, status, token);
        }
    }

    private async Task NotifyAsync(RepositoryScan scan, int progress, ScanStatus status, CancellationToken token)
    {
        try
        {
            if (scan.RequestedByUserId is Guid user)
            {
                await notifications.PublishAsync(user, scan.WorkspaceId, scan.RepositoryId, scan.Id, progress, status, token);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Repository scan {ScanId} progress could not be published", scan.Id);
        }
    }

    private async Task<bool> CanScanAsync(RepositoryScan scan, Guid user, CancellationToken token) =>
        await catalog.FindAsync(user, scan.WorkspaceId, scan.RepositoryId, token) is not null;

    private Task<ProviderBinding?> GetProviderAsync(Guid workspace, Guid repository, CancellationToken token) =>
        (from repo in database.Repositories
         join install in database.GitHubInstallations on repo.GitHubInstallationId equals install.Id
         where repo.Id == repository && repo.WorkspaceId == workspace && repo.Status == RepositoryStatus.Connected &&
            install.WorkspaceId == workspace && install.SuspendedAtUtc == null
         select new ProviderBinding(install.GitHubInstallationId, repo.GitHubRepositoryId)).SingleOrDefaultAsync(token);

    private static string Coverage(IEnumerable<string> limitations, int files, int nodes, int edges) =>
        JsonSerializer.Serialize(new { limitations = limitations.Order(StringComparer.Ordinal), files, nodes, edges }, Json);

    private sealed record ProviderBinding(long InstallationId, long RepositoryId);
}
