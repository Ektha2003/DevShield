using System.Text.Json;
using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Domain;
using DevShield.Infrastructure.CodeRipple;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.IntentLock;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DevShield.Infrastructure.Pipeline;

public sealed class PipelineProcessor(ApplicationDbContext database, IIntentGitHubSource source, IntentEvaluator intent,
    RippleEngine ripple, PipelineQueue queue, PipelineCheckPublisher checks,
    IPipelineProgress progress, TimeProvider time, ILogger<PipelineProcessor> logger)
{
    private const int MaxAttempts = 4;

    private IQueryable<AnalysisRun> Available(DateTimeOffset now) => database.AnalysisRuns.Where(run =>
        run.AnalyzerVersion == PipelineQueue.Version && run.SupersededAtUtc == null &&
        (run.Status == AnalysisStatus.Queued || run.Status == AnalysisStatus.Running) &&
        (run.LeaseUntilUtc == null || run.LeaseUntilUtc <= now));

    public Task<List<Guid>> DueAsync(CancellationToken token) => Available(time.GetUtcNow()).AsNoTracking()
        .OrderBy(run => run.CreatedAtUtc).ThenBy(run => run.Id).Select(run => run.Id).Take(4).ToListAsync(token);

    public async Task ProcessAsync(Guid id, CancellationToken stoppingToken)
    {
        var lease = Guid.NewGuid();
        var now = time.GetUtcNow();
        if (await Available(now).Where(run => run.Id == id).ExecuteUpdateAsync(update => update
            .SetProperty(run => run.Status, AnalysisStatus.Running).SetProperty(run => run.StartedAtUtc, now)
            .SetProperty(run => run.LeaseId, lease).SetProperty(run => run.LeaseUntilUtc, now.AddMinutes(5))
            .SetProperty(run => run.UpdatedAtUtc, now).SetProperty(run => run.PipelineProgress, 10)
            .SetProperty(run => run.PipelineAttempts, run => run.PipelineAttempts + 1), stoppingToken) != 1)
        {
            return;
        }

        var run = await database.AnalysisRuns.AsNoTracking().SingleAsync(item => item.Id == id, stoppingToken);
        var inputs = JsonSerializer.Deserialize<PipelineInputs>(run.PipelineInputsJson!, PipelineQueue.Json)!;
        var errors = new List<string>();
        IntentWork? work = null;
        IntentEvaluation? evaluation = null;
        IReadOnlyList<IntentFinding> findings = [];
        RippleResult? impact = null;
        var status = AnalysisStatus.Completed;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        var token = deadline.Token;
        try
        {
            if (await PipelineRepository.AccessAsync(database, run, inputs.TargetBranch, token) is not { } access)
            {
                status = AnalysisStatus.Cancelled;
                errors.Add("repository-access-or-revision-changed");
            }
            else if (run.PipelineAttempts > MaxAttempts)
            {
                status = AnalysisStatus.Failed;
                errors.Add("analysis-attempt-limit");
            }
            else
            {
                await NotifyAsync(run, AnalysisStatus.Running, 10, token);
                await checks.PublishAsync(id, token);
                if (!await AdvanceAsync(run, lease, 20, token))
                {
                    return;
                }

                work = await source.CompareAsync(access.Installation, access.Repository, access.FullName, access.PullNumber,
                    run.BaseSha, run.HeadSha, inputs.TargetBranch, token);
                if (work.HeadSha != run.HeadSha || work.TargetBaseSha != run.BaseSha)
                {
                    throw new InvalidOperationException("Pull request comparison revisions differ from the queued revisions.");
                }

                if (work.RevisionUnavailable)
                {
                    status = AnalysisStatus.Cancelled;
                    errors.Add("repository-access-or-revision-changed");
                }
                else
                {
                    try
                    {
                        var evidence = await source.FetchEvidenceAsync(access.Installation, access.Repository, access.FullName,
                            work, inputs.Intent, token);
                        findings = intent.Evaluate(evidence, token);
                        evaluation = evidence;
                    }
                    catch (Exception exception) when (CanKeepOtherEngine(exception, token))
                    {
                        evaluation = null;
                        errors.Add("intentlock-evidence-unavailable");
                        LogEngineFailure(run.Id, "IntentLock", exception);
                    }

                    if (!await AdvanceAsync(run, lease, 55, token))
                    {
                        return;
                    }

                    try
                    {
                        var visible = new List<RippleMapping>();
                        foreach (var mapping in inputs.Ripple.Mappings)
                        {
                            if (await queue.IsMappingVisibleAsync(run.WorkspaceId, run.RepositoryId, mapping, token))
                            {
                                visible.Add(mapping);
                            }
                        }
                        string[] gaps = visible.Count == inputs.Ripple.Mappings.Length ? [] : ["consumer-access-changed"];
                        impact = await ripple.EvaluateAsync(run, inputs.Ripple with { Mappings = visible.ToArray() },
                            work, access.Installation, access.Repository, access.FullName, gaps, token);
                    }
                    catch (Exception exception) when (CanKeepOtherEngine(exception, token))
                    {
                        errors.Add("coderipple-evidence-unavailable");
                        LogEngineFailure(run.Id, "CodeRipple", exception);
                    }
                }
            }
        }
        catch (GitHubAuthorizationException)
        {
            status = AnalysisStatus.Cancelled;
            errors.Add("github-authorisation-revoked");
        }
        catch (GitHubUnavailableException exception) when (work is null && run.PipelineAttempts < MaxAttempts &&
            !stoppingToken.IsCancellationRequested)
        {
            var retry = time.GetUtcNow() + (exception.RetryAfter ?? TimeSpan.FromMinutes(run.PipelineAttempts));
            await Active(run.Id, lease).ExecuteUpdateAsync(update => update
                .SetProperty(item => item.Status, AnalysisStatus.Queued).SetProperty(item => item.LeaseId, (Guid?)null)
                .SetProperty(item => item.LeaseUntilUtc, retry).SetProperty(item => item.PipelineProgress, 0)
                .SetProperty(item => item.UpdatedAtUtc, time.GetUtcNow()), stoppingToken);
            return;
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            status = work is null ? AnalysisStatus.Failed : AnalysisStatus.Partial;
            errors.Add("analysis-time-limit");
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            status = work is null ? AnalysisStatus.Failed : AnalysisStatus.Partial;
            errors.Add("analysis-processing-failed");
            LogEngineFailure(run.Id, "Pipeline", exception);
        }

        stoppingToken.ThrowIfCancellationRequested();
        if (await CommitAsync(run, lease, inputs, work, evaluation, findings, impact, status, errors, stoppingToken) is { } final)
        {
            await NotifyAsync(run, final, 100, stoppingToken);
            await checks.PublishAsync(id, stoppingToken);
        }
    }

    private async Task<AnalysisStatus?> CommitAsync(AnalysisRun snapshot, Guid lease, PipelineInputs inputs, IntentWork? work,
        IntentEvaluation? evaluation, IReadOnlyList<IntentFinding> findings, RippleResult? impact, AnalysisStatus status,
        List<string> errors, CancellationToken token)
    {
        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(snapshot.RepositoryId), token);
        var run = await Active(snapshot.Id, lease).SingleOrDefaultAsync(token);
        if (run is null)
        {
            return null;
        }

        if (await PipelineRepository.AccessAsync(database, run, inputs.TargetBranch, token) is null)
        {
            status = AnalysisStatus.Cancelled;
            errors.Add("repository-access-or-revision-changed");
        }

        if (status != AnalysisStatus.Cancelled)
        {
            if (work is not null)
            {
                run.MergeBaseSha = work.MergeBaseSha;
            }

            if (evaluation is not null)
            {
                IntentRunProcessor.PersistFindings(database, run, evaluation, findings);
                IntentRunProcessor.PersistVerifiedTests(database, run, evaluation.Tests);
                run.IntentEvidenceJson = IntentRunProcessor.Evidence(evaluation);
            }
            else
            {
                AddCoverage(run, "IntentLock", "Required IntentLock verification could not be completed.");
            }

            if (work is not null && impact is not null)
            {
                var allowed = new HashSet<Guid> { run.RepositoryId };
                foreach (var group in inputs.Ripple.Mappings.GroupBy(item => item.Mapping.ConsumerRepositoryId))
                {
                    foreach (var mapping in group)
                    {
                        if (await queue.IsMappingVisibleAsync(run.WorkspaceId, run.RepositoryId, mapping, token))
                        {
                            allowed.Add(group.Key);
                            break;
                        }
                    }
                }

                var graph = RippleQueries.Filter(impact.Graph, allowed);
                if (graph.Nodes.Length != impact.Graph.Nodes.Length)
                {
                    impact = impact with { Graph = graph, Coverage = [.. impact.Coverage, "consumer-access-changed"] };
                }
                run.ImpactResultJson = JsonSerializer.Serialize(impact, RippleQueue.Json);
                RippleProcessor.AddFindings(database, run, work, impact);
            }
            else
            {
                AddCoverage(run, "CodeRipple", "CodeRipple impact verification could not be completed.");
            }
        }

        var rows = database.ChangeTracker.Entries<AnalysisFinding>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity).Select(item => new RiskEvidence(item.Engine, item.Category, item.Severity, item.OverrideId != null));
        var risk = PipelineRiskCalculator.Calculate(rows, inputs.Policy, evaluation is not null && status != AnalysisStatus.Cancelled);
        var coverage = errors.Concat(impact?.Coverage ?? []).Distinct(StringComparer.Ordinal).ToArray();
        if (status == AnalysisStatus.Completed && (risk.Incomplete > 0 || !risk.RequiredVerificationComplete || coverage.Length > 0))
        {
            status = AnalysisStatus.Partial;
        }

        var selectors = IntentEvaluator.EffectiveRules(inputs.Intent)
            .Where(rule => rule.Spec.Type == ProtectionRuleType.RequiredRegressionTest ||
                rule.Spec.Type == ProtectionRuleType.BehaviourAssertion && rule.Spec.Assertion == "test")
            .Select(rule => rule.Spec.Test!).Distinct().ToArray();
        var regression = selectors.Length == 0 ? "Not configured" :
            status == AnalysisStatus.Cancelled || evaluation is null ? "Not verified" :
            selectors.Any(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "fail") ? "Failed" :
            selectors.All(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "pass") ? "Passed" :
            selectors.Any(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "untrusted") ? "Untrusted workflow" :
            selectors.Any(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "missing-artifact") ? "Missing artifact" :
            selectors.Any(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "cancelled") ? "Cancelled" :
            selectors.Any(s => evaluation.Tests.GetValueOrDefault(s)?.Status == "pending") ? "Pending" : "Not verified";
        run.PipelineRiskLevel = (int)risk.Level;
        run.IntentVerdict = risk.Verdict(status);
        run.PipelineSummaryJson = JsonSerializer.Serialize(new PipelineSummary(risk, run.IntentVerdict,
            status == AnalysisStatus.Cancelled ? "Cancelled" : impact is null ? "Unavailable" :
            impact.Coverage.Length == 0 ? "Complete" : "Partial", coverage, regression,
            impact?.BaseFiles, impact?.HeadFiles, new Dictionary<string, string>
            {
                ["Changed files"] = work?.Complete == true ? "Complete" : "Incomplete",
                ["IntentLock"] = run.IntentVerdict,
                ["CodeRipple"] = impact is null ? "Unavailable" : impact.Coverage.Length > 0 ? "Partial" : "Complete",
                ["API comparison"] = impact is null ? "Unavailable" :
                    impact.ApiChanges.Any(change => change.Compatibility == ApiCompatibility.Unknown) ||
                    coverage.Contains("contract-document-limit") ? "Incomplete" : $"{impact.ApiChanges.Length} changes",
                ["Database changes"] = impact is null ? "Unavailable" :
                    coverage.Any(reason => reason.Contains("migration") || reason.Contains("changed-source")) ?
                        "Incomplete" : $"{impact.SchemaChanges.Length} supported operations",
                ["Dependency traversal"] = impact is null ? "Unavailable" :
                    impact.Graph.Truncated ? "Truncated" : $"{impact.Graph.Paths.Length} impact paths",
                ["Consumer mappings"] = inputs.Ripple.Mappings.Length == 0 ? "Not configured" :
                    impact is null || coverage.Any(reason => reason.Contains("consumer")) ? "Incomplete" :
                    $"{inputs.Ripple.Mappings.Length} configured",
                ["Regression"] = regression
            }), PipelineQueue.Json);
        run.Status = status;
        run.PipelineProgress = 100;
        run.FinishedAtUtc = time.GetUtcNow();
        run.LeaseId = null;
        run.LeaseUntilUtc = null;
        run.CheckState = "Pending";
        run.CheckAttempts = 0;
        run.CheckRetryAtUtc = null;
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return status;
    }

    private IQueryable<AnalysisRun> Active(Guid id, Guid lease) => database.AnalysisRuns.Where(item => item.Id == id &&
        item.LeaseId == lease && item.SupersededAtUtc == null && item.Status == AnalysisStatus.Running);

    private async Task<bool> AdvanceAsync(AnalysisRun run, Guid lease, int percent, CancellationToken token)
    {
        if (await Active(run.Id, lease).ExecuteUpdateAsync(update => update.SetProperty(item => item.PipelineProgress, percent)
            .SetProperty(item => item.UpdatedAtUtc, time.GetUtcNow()), token) != 1)
        {
            return false;
        }

        await NotifyAsync(run, AnalysisStatus.Running, percent, token);
        return true;
    }

    private async Task NotifyAsync(AnalysisRun run, AnalysisStatus status, int percent, CancellationToken token)
    {
        try
        {
            await progress.PublishAsync(new ReportProgress(run.WorkspaceId, run.RepositoryId, run.Id, run.HeadSha, status, percent), token);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("Progress broadcast for analysis {AnalysisId} failed with {ErrorType}", run.Id, exception.GetType().Name);
        }
    }

    private static bool CanKeepOtherEngine(Exception exception, CancellationToken token) =>
        !token.IsCancellationRequested && exception is not GitHubAuthorizationException;

    private void LogEngineFailure(Guid run, string engine, Exception exception) =>
        logger.LogWarning("{Engine} analysis {AnalysisId} encountered {ErrorType}", engine, run, exception.GetType().Name);

    private void AddCoverage(AnalysisRun run, string engine, string message) => database.AnalysisFindings.Add(new AnalysisFinding
    {
        WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, AnalysisRunId = run.Id, Engine = engine,
        BaseSha = run.MergeBaseSha ?? run.BaseSha, HeadSha = run.HeadSha, RuleKey = "coverage:unavailable",
        Category = FindingCategory.IncompleteVerification, Confidence = FindingConfidence.Unknown, Severity = FindingSeverity.Info,
        DetectionStatus = "Unknown", Summary = message, Remediation = "Review access and retry the current analysis."
    });
}

internal static class PipelineRepository
{
    internal static Task<Provider?> AccessAsync(ApplicationDbContext database, AnalysisRun run, string? targetBranch,
        CancellationToken token) =>
        (from repository in database.Repositories.AsNoTracking()
         join installation in database.GitHubInstallations on repository.GitHubInstallationId equals installation.Id
         join pull in database.PullRequests on repository.Id equals pull.RepositoryId
         where repository.Id == run.RepositoryId && repository.WorkspaceId == run.WorkspaceId &&
            repository.Status == RepositoryStatus.Connected && installation.WorkspaceId == run.WorkspaceId &&
            installation.SuspendedAtUtc == null && pull.Id == run.PullRequestId && pull.WorkspaceId == run.WorkspaceId &&
            pull.HeadSha == run.HeadSha && pull.BaseSha == run.BaseSha && pull.BaseBranch == targetBranch && pull.ClosedAtUtc == null
         select new Provider(installation.GitHubInstallationId, repository.GitHubRepositoryId, repository.FullName, pull.Number))
        .SingleOrDefaultAsync(token);

    internal sealed record Provider(long Installation, long Repository, string FullName, int PullNumber);
}
