using System.Text.Json;
using DevShield.Analysis;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Domain;
using DevShield.Infrastructure.CodeRipple;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.IntentLock;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.Pipeline;

public sealed class PipelineQueue(ApplicationDbContext database, IRepositoryCatalogService catalog,
    IntentRunQueue intentQueue, RiskPolicy policy, TimeProvider time)
{
    public const string Version = "devshield-v1";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PipelineReport?> RequestAsync(Guid user, Guid workspace, Guid id, CancellationToken token,
        Guid? retryId = null)
    {
        var candidate = await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == id && item.WorkspaceId == workspace, token);
        if (candidate is null || await catalog.FindAsync(user, workspace, candidate.RepositoryId, token) is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(candidate.RepositoryId), token);
        if (await catalog.FindAsync(user, workspace, candidate.RepositoryId, token) is null)
        {
            return null;
        }

        var pull = await database.PullRequests.SingleAsync(item => item.Id == id && item.WorkspaceId == workspace, token);
        if (pull.ClosedAtUtc is not null)
        {
            throw new IntentConflictException("The pull request is closed or unavailable.");
        }

        if (retryId is Guid previousId)
        {
            var previous = await database.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(run =>
                run.Id == previousId && run.WorkspaceId == workspace && run.PullRequestId == id &&
                run.RepositoryId == pull.RepositoryId && run.AnalyzerVersion == Version, token);
            if (previous is null)
            {
                return null;
            }

            if (previous.SupersededAtUtc is not null || previous.HeadSha != pull.HeadSha || previous.BaseSha != pull.BaseSha ||
                previous.Status is AnalysisStatus.Running or AnalysisStatus.Queued)
            {
                throw new IntentConflictException("Only the current finished analysis can be retried.");
            }
        }

        var run = await EnqueueLockedAsync(pull, token, retryId is not null);
        if (database.Entry(run).State == EntityState.Added)
        {
            database.AuditLogs.Add(new AuditLog
            {
                WorkspaceId = workspace, RepositoryId = pull.RepositoryId, ActorUserId = user,
                TargetId = run.Id, TargetType = "AnalysisRun",
                Action = retryId is null ? "pipeline.requested" : "pipeline.retried"
            });
        }
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return View(run);
    }

    public async Task<PipelineReport?> CancelAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var candidate = await database.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(item =>
            item.Id == id && item.WorkspaceId == workspace && item.AnalyzerVersion == Version, token);
        if (candidate is null || await catalog.FindAsync(user, workspace, candidate.RepositoryId, token) is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(candidate.RepositoryId), token);
        if (await catalog.FindAsync(user, workspace, candidate.RepositoryId, token) is null)
        {
            return null;
        }

        var run = await database.AnalysisRuns.SingleAsync(item => item.Id == id && item.WorkspaceId == workspace, token);
        if (run.SupersededAtUtc is not null || run.Status is not (AnalysisStatus.Queued or AnalysisStatus.Running))
        {
            throw new IntentConflictException("Only an active queued or running analysis can be cancelled.");
        }

        End(run, time.GetUtcNow());
        run.CheckState = "Pending";
        run.CheckRetryAtUtc = null;
        run.CheckAttempts = 0;
        database.AuditLogs.Add(new AuditLog
        {
            WorkspaceId = workspace, RepositoryId = run.RepositoryId, ActorUserId = user, TargetId = run.Id,
            Action = "pipeline.cancelled", TargetType = "AnalysisRun"
        });
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return View(run);
    }

    internal async Task<AnalysisRun> EnqueueLockedAsync(PullRequest pull, CancellationToken token,
        bool retry = false)
    {
        var intent = await intentQueue.InputsAsync(pull, token);
        var linked = await PinConsumersAsync(pull, token);
        var inputs = new PipelineInputs(pull.BaseBranch, intent,
            new RippleInputs(3, [], Guid.Empty, pull.BaseBranch, linked), policy);
        var json = JsonSerializer.Serialize(inputs, Json);
        var workflows = DevShield.Analysis.IntentLock.IntentEvaluator.EffectiveRules(intent)
            .Where(item => item.Spec.Test is not null).Select(item => item.Spec.Test!.WorkflowId).Distinct().ToArray();
        var observations = await database.Set<WorkflowRunObservation>().AsNoTracking().Where(item =>
            item.WorkspaceId == pull.WorkspaceId && item.RepositoryId == pull.RepositoryId && item.HeadSha == pull.HeadSha &&
            item.Status == "completed" && workflows.Contains(item.WorkflowId))
            .OrderByDescending(item => item.ProviderUpdatedAtUtc).ThenBy(item => item.Id).Take(50)
            .Select(item => new { item.ProviderRunId, item.Attempt, item.Conclusion, item.ProviderUpdatedAtUtc })
            .ToListAsync(token);
        var key = AnalysisInputFingerprint.Compute([Version, pull.BaseSha, pull.HeadSha, json,
            JsonSerializer.Serialize(observations, Json)]);

        var active = await database.AnalysisRuns.Where(run => run.WorkspaceId == pull.WorkspaceId &&
            run.RepositoryId == pull.RepositoryId && run.PullRequestId == pull.Id && run.AnalyzerVersion == Version &&
            run.SupersededAtUtc == null).ToListAsync(token);
        var same = active.OrderByDescending(run => run.Id).FirstOrDefault(run => run.PipelineInputKey == key);
        if (same is not null && !retry)
        {
            return same;
        }

        foreach (var stale in active)
        {
            Supersede(stale, time.GetUtcNow());
        }

        var run = new AnalysisRun
        {
            WorkspaceId = pull.WorkspaceId, RepositoryId = pull.RepositoryId, PullRequestId = pull.Id,
            BaseSha = pull.BaseSha, HeadSha = pull.HeadSha, DevelopmentIntentId = intent.IntentVersionId,
            PolicyRevision = intent.PolicyVersion, AnalyzerVersion = Version, Status = AnalysisStatus.Queued,
            PipelineInputKey = key, PipelineInputsJson = json,
            InputFingerprint = AnalysisInputFingerprint.Compute([key, Guid.NewGuid().ToString("N")]),
            CheckState = "Pending"
        };
        database.AnalysisRuns.Add(run);
        return run;
    }

    internal async Task InvalidateLockedAsync(PullRequest pull, CancellationToken token)
    {
        var current = await database.AnalysisRuns.Where(item => item.WorkspaceId == pull.WorkspaceId &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.SupersededAtUtc == null &&
            item.AnalyzerVersion == Version).ToListAsync(token);
        foreach (var run in current)
        {
            Supersede(run, time.GetUtcNow());
        }
    }

    internal async Task<bool> IsMappingVisibleAsync(Guid workspace, Guid repo, RippleMapping mapping,
        CancellationToken token)
    {
        var id = mapping.Mapping.Id;
        var creator = await database.ConsumerMappings.AsNoTracking().Where(item => item.Id == id &&
            item.WorkspaceId == workspace && item.RepositoryId == repo && item.RemovedAtUtc == null &&
            item.ConsumerRepositoryId == mapping.Mapping.ConsumerRepositoryId).Select(item => (Guid?)item.CreatedBy)
            .SingleOrDefaultAsync(token);
        return creator is Guid owner && await catalog.FindAsync(owner, workspace, repo, token) is not null &&
            await catalog.FindAsync(owner, workspace, mapping.Mapping.ConsumerRepositoryId, token) is not null;
    }

    private async Task<RippleMapping[]> PinConsumersAsync(PullRequest pull, CancellationToken token)
    {
        var candidates = await database.ConsumerMappings.AsNoTracking().Where(item => item.WorkspaceId == pull.WorkspaceId &&
            item.RepositoryId == pull.RepositoryId && item.RemovedAtUtc == null).OrderBy(item => item.Id).Take(100)
            .Select(item => new ConsumerMappingView(item.Id, item.RepositoryId, item.ConsumerRepositoryId,
                item.Method, item.Route, item.ConsumerPath == "" ? null : item.ConsumerPath)).ToListAsync(token);

        var output = new List<RippleMapping>();
        foreach (var group in candidates.GroupBy(item => item.ConsumerRepositoryId))
        {
            var scan = await database.RepositoryScans.AsNoTracking().Where(item => item.WorkspaceId == pull.WorkspaceId &&
                item.RepositoryId == group.Key && (item.Status == ScanStatus.Completed || item.Status == ScanStatus.Partial))
                .OrderByDescending(item => item.CreatedAtUtc).ThenByDescending(item => item.Id)
                .Select(item => new { item.Id, item.CommitSha }).FirstOrDefaultAsync(token);
            foreach (var item in group)
            {
                var mapping = new RippleMapping(item, scan?.Id, scan?.CommitSha);
                if (await IsMappingVisibleAsync(pull.WorkspaceId, pull.RepositoryId, mapping, token))
                {
                    output.Add(mapping);
                }
            }
        }

        return output.OrderBy(item => item.Mapping.Id).ToArray();
    }

    private static void Supersede(AnalysisRun run, DateTimeOffset now)
    {
        run.SupersededAtUtc = now;
        if (run.Status is AnalysisStatus.Queued or AnalysisStatus.Running)
        {
            End(run, now);
        }

        run.CheckState = "Superseded";
    }

    private static void End(AnalysisRun run, DateTimeOffset now)
    {
        run.Status = AnalysisStatus.Cancelled;
        run.FinishedAtUtc = now;
        run.LeaseId = null;
        run.LeaseUntilUtc = null;
        run.PipelineProgress = 100;
    }

    internal static PipelineReport View(AnalysisRun run) => new(run.Id, run.RepositoryId, run.PullRequestId, run.BaseSha,
        run.HeadSha, run.MergeBaseSha, run.Status, run.PipelineProgress, (RiskLevel?)run.PipelineRiskLevel,
        run.PipelineSummaryJson is { } json ? JsonSerializer.Deserialize<PipelineSummary>(json, Json) : null,
        run.CheckState, run.CreatedAtUtc, run.FinishedAtUtc, run.SupersededAtUtc, run.DevelopmentIntentId, run.PolicyRevision);
}
