using System.Text.Json;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.IntentLock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DevShield.Infrastructure.CodeRipple;

public sealed class RippleProcessor(ApplicationDbContext database, IIntentGitHubSource comparison,
    RippleEngine engine, IRepositoryCatalogService catalog, TimeProvider time, ILogger<RippleProcessor> logger)
{
    public Task<List<Guid>> DueAsync(CancellationToken token)
    {
        var now = time.GetUtcNow();
        return database.AnalysisRuns.AsNoTracking().Where(run => run.AnalyzerVersion == RippleQueue.Version &&
            run.SupersededAtUtc == null && (run.Status == AnalysisStatus.Queued || run.Status == AnalysisStatus.Running) &&
            (run.LeaseUntilUtc == null || run.LeaseUntilUtc <= now))
            .OrderBy(run => run.CreatedAtUtc).ThenBy(run => run.Id).Select(run => run.Id).Take(3).ToListAsync(token);
    }

    public async Task ProcessAsync(Guid id, CancellationToken stoppingToken)
    {
        var now = time.GetUtcNow();
        var lease = Guid.NewGuid();
        var updated = await database.AnalysisRuns.Where(run => run.Id == id && run.AnalyzerVersion == RippleQueue.Version &&
            run.SupersededAtUtc == null && (run.Status == AnalysisStatus.Queued || run.Status == AnalysisStatus.Running) &&
            (run.LeaseUntilUtc == null || run.LeaseUntilUtc <= now))
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, AnalysisStatus.Running)
                .SetProperty(run => run.LeaseId, lease).SetProperty(run => run.LeaseUntilUtc, now.AddMinutes(5))
                .SetProperty(run => run.StartedAtUtc, now).SetProperty(run => run.UpdatedAtUtc, now)
                .SetProperty(run => run.ImpactAttempts, run => run.ImpactAttempts + 1), stoppingToken);
        if (updated != 1)
        {
            return;
        }

        var run = await database.AnalysisRuns.AsNoTracking().SingleAsync(item => item.Id == id, stoppingToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(180));
        var token = deadline.Token;
        try
        {
            var inputs = JsonSerializer.Deserialize<RippleInputs>(run.ImpactInputsJson!, RippleQueue.Json)!;
            var access = await ProviderAsync(run, token);
            if (access is null || await catalog.FindAsync(inputs.RequestedBy, run.WorkspaceId, run.RepositoryId, token) is null)
            {
                await StopAsync(run, lease, AnalysisStatus.Cancelled, "repository-access-or-revision-changed", stoppingToken);
                return;
            }

            if (run.ImpactAttempts > 4)
            {
                await StopAsync(run, lease, AnalysisStatus.Failed, "analysis-attempt-limit", stoppingToken);
                return;
            }

            var visible = new List<RippleMapping>();
            var visibility = new Dictionary<Guid, bool>();
            foreach (var mapping in inputs.Mappings)
            {
                var consumer = mapping.Mapping.ConsumerRepositoryId;
                if (!visibility.TryGetValue(consumer, out var allowed))
                {
                    allowed = await catalog.FindAsync(inputs.RequestedBy, run.WorkspaceId, consumer, token) is not null;
                    visibility.Add(consumer, allowed);
                }
                if (allowed)
                {
                    visible.Add(mapping);
                }
            }

            string[] coverage = visible.Count == inputs.Mappings.Length ? [] : ["consumer-access-changed"];
            var work = await comparison.CompareAsync(access.Installation, access.ProviderRepository, access.FullName,
                access.PullNumber, run.BaseSha, run.HeadSha, inputs.BaseBranch, token);
            var result = await engine.EvaluateAsync(run, inputs with { Mappings = visible.ToArray() },
                work, access.Installation, access.ProviderRepository, access.FullName, coverage, token);
            await StoreAsync(run, lease, inputs.RequestedBy, work, result, token);
        }
        catch (GitHubAuthorizationException)
        {
            await StopAsync(run, lease, AnalysisStatus.Cancelled, "github-access-denied", stoppingToken);
        }
        catch (GitHubUnavailableException error) when (run.ImpactAttempts < 4 && !stoppingToken.IsCancellationRequested)
        {
            await StopAsync(run, lease, AnalysisStatus.Queued, "github-temporarily-unavailable", stoppingToken,
                time.GetUtcNow() + (error.RetryAfter ?? TimeSpan.FromMinutes(run.ImpactAttempts)));
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            await StopAsync(run, lease, AnalysisStatus.Partial, "analysis-time-limit", stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("CodeRipple run {AnalysisRunId} failed with {ErrorType}", run.Id, exception.GetType().Name);
            await StopAsync(run, lease, AnalysisStatus.Failed, "analysis-failed", stoppingToken);
        }
    }

    private async Task StoreAsync(AnalysisRun run, Guid lease, Guid requester, IntentWork comparison,
        RippleResult result, CancellationToken token)
    {
        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(run.RepositoryId), token);
        var current = await database.AnalysisRuns.SingleOrDefaultAsync(item => item.Id == run.Id &&
            item.LeaseId == lease && item.SupersededAtUtc == null && item.Status == AnalysisStatus.Running, token);
        if (current is null)
        {
            return;
        }

        if (await ProviderAsync(run, token) is null ||
            await catalog.FindAsync(requester, run.WorkspaceId, run.RepositoryId, token) is null)
        {
            current.Status = AnalysisStatus.Cancelled;
        }
        else
        {
            var allowed = new HashSet<Guid> { run.RepositoryId };
            foreach (var consumer in result.Graph.Nodes.Select(node => node.RepositoryId).Distinct().Where(id => id != run.RepositoryId))
            {
                if (await catalog.FindAsync(requester, run.WorkspaceId, consumer, token) is not null)
                {
                    allowed.Add(consumer);
                }
            }

            var filtered = RippleQueries.Filter(result.Graph, allowed);
            if (filtered.Nodes.Length != result.Graph.Nodes.Length)
            {
                result = result with { Graph = filtered, Coverage = [..result.Coverage, "consumer-access-changed"] };
            }

            current.MergeBaseSha = comparison.MergeBaseSha;
            current.Status = result.Coverage.Length > 0 ? AnalysisStatus.Partial : AnalysisStatus.Completed;
            current.ImpactResultJson = JsonSerializer.Serialize(result, RippleQueue.Json);
            AddFindings(database, run, comparison, result);
        }

        current.LeaseId = null;
        current.LeaseUntilUtc = null;
        current.FinishedAtUtc = time.GetUtcNow();
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    internal static void AddFindings(ApplicationDbContext database, AnalysisRun run, IntentWork comparison, RippleResult result)
    {
        foreach (var change in result.Changes.Where(item => item.Kind is "MethodSignatureChanged" or "MethodRemoved" or
            "ClassRemoved" or "DtoPropertyRemoved" or "DtoPropertyChanged" or "ControllerRouteChanged" or
            "ControllerHttpMethodChanged" or "DependencyReferencesChanged"))
        {
            Add($"source:{change.Kind}", change.Path, change.Line, change.Explanation, FindingCategory.PotentialImpact,
                FindingSeverity.Medium, FindingConfidence.Medium, "PotentialImpact",
                new { change.Symbol, change.PreviousPath }, "Review callers and run targeted consumer tests.");
        }

        foreach (var change in result.ApiChanges)
        {
            var (category, severity, confidence) = change.Compatibility switch
            {
                ApiCompatibility.Breaking => (FindingCategory.ConfirmedViolation, FindingSeverity.High, FindingConfidence.Confirmed),
                ApiCompatibility.NonBreaking => (FindingCategory.Informational, FindingSeverity.Info, FindingConfidence.Confirmed),
                ApiCompatibility.PotentiallyBreaking => (FindingCategory.PotentialImpact, FindingSeverity.Medium, FindingConfidence.Medium),
                _ => (FindingCategory.IncompleteVerification, FindingSeverity.Medium, FindingConfidence.Unknown)
            };
            Add($"api:{change.Kind}", change.Path, null, change.Explanation, category, severity, confidence,
                change.Compatibility.ToString(), new { change.Method, change.Route, change.Element },
                "Review this checked-in contract change with the affected API consumers.");
        }

        foreach (var change in result.SchemaChanges)
        {
            Add($"schema:{change.Operation}", change.Path, change.Line, change.Explanation, FindingCategory.PotentialImpact,
                change.Confidence == FindingConfidence.Confirmed ? FindingSeverity.High : FindingSeverity.Medium,
                change.Confidence, change.Confidence == FindingConfidence.Confirmed ? "ConfirmedSchemaRisk" : "PotentialSchemaRisk",
                new { change.Schema, change.Table, change.Column, change.NewName, change.OldNullable, change.NewNullable,
                    change.OldType, change.NewType },
                "Review the migration and affected clients against the deployed schema and representative data.");
        }

        var localNodeIds = result.Graph.Nodes.Where(item => item.RepositoryId == run.RepositoryId)
            .Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in result.Graph.Paths.Where(item => item.Distance > 0 &&
            item.Steps.All(step => localNodeIds.Contains(step.SourceId) && localNodeIds.Contains(step.TargetId))))
        {
            Add("dependency:downstream", null, null, "An indexed or declared dependency leads from a changed node to a downstream consumer.",
                FindingCategory.PotentialImpact, FindingSeverity.Medium, item.Confidence, "PotentialImpact",
                new { item.Distance, relationships = item.Steps.Select(step => step.Kind) },
                "Inspect the impact path and verify the affected consumer with its tests.");
        }

        foreach (var gap in result.Coverage)
        {
            Add("coverage:incomplete", null, null, "Part of the configured CodeRipple analysis could not be verified.",
                FindingCategory.IncompleteVerification, FindingSeverity.Info, FindingConfidence.Unknown, "Unknown",
                new { reason = gap }, "Review the coverage details before relying on the impact assessment.");
        }

        void Add(string key, string? path, int? line, string explanation, FindingCategory category, FindingSeverity severity,
            FindingConfidence confidence, string detection, object evidence, string remediation)
        {
            database.AnalysisFindings.Add(new AnalysisFinding
            {
                WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, AnalysisRunId = run.Id,
                Engine = "CodeRipple", RuleKey = key, Summary = explanation, Severity = severity, Confidence = confidence,
                Category = category, Path = string.IsNullOrEmpty(path) ? null : path, Line = line, BaseSha = comparison.MergeBaseSha,
                HeadSha = run.HeadSha, Remediation = remediation, DetectionStatus = detection,
                EvidenceJson = JsonSerializer.Serialize(evidence, RippleQueue.Json)
            });
        }
    }

    private Task<Provider?> ProviderAsync(AnalysisRun run, CancellationToken token) =>
        (from repository in database.Repositories.AsNoTracking()
         join installation in database.GitHubInstallations on repository.GitHubInstallationId equals installation.Id
         join pull in database.PullRequests on repository.Id equals pull.RepositoryId
         where repository.Id == run.RepositoryId && repository.WorkspaceId == run.WorkspaceId &&
            repository.Status == RepositoryStatus.Connected && installation.WorkspaceId == run.WorkspaceId &&
            installation.SuspendedAtUtc == null && pull.Id == run.PullRequestId && pull.WorkspaceId == run.WorkspaceId &&
            pull.HeadSha == run.HeadSha && pull.BaseSha == run.BaseSha && pull.ClosedAtUtc == null
         select new Provider(installation.GitHubInstallationId, repository.GitHubRepositoryId, repository.FullName, pull.Number))
        .SingleOrDefaultAsync(token);

    private Task<int> StopAsync(AnalysisRun run, Guid lease, AnalysisStatus status, string reason,
        CancellationToken token, DateTimeOffset? retry = null)
    {
        var now = time.GetUtcNow();
        var result = JsonSerializer.Serialize(new RippleResult([], [], [], new RippleGraph([], [], [], false), [reason]), RippleQueue.Json);
        return database.AnalysisRuns.Where(item => item.Id == run.Id && item.LeaseId == lease && item.SupersededAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, status)
                .SetProperty(item => item.ImpactResultJson, result).SetProperty(item => item.LeaseId, (Guid?)null)
                .SetProperty(item => item.LeaseUntilUtc, retry).SetProperty(item => item.UpdatedAtUtc, now)
                .SetProperty(item => item.FinishedAtUtc, status == AnalysisStatus.Queued ? null : now), token);
    }

    private sealed record Provider(long Installation, long ProviderRepository, string FullName, int PullNumber);
}
