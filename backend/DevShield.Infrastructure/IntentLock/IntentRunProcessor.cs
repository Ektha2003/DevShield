using System.Text.Json;
using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DevShield.Infrastructure.IntentLock;

public sealed class IntentRunProcessor(ApplicationDbContext database, IIntentGitHubSource source,
    IntentEvaluator evaluator, TimeProvider time, ILogger<IntentRunProcessor> logger)
{
    public Task<List<Guid>> DueAsync(CancellationToken token)
    {
        var now = time.GetUtcNow();
        return database.AnalysisRuns.AsNoTracking().Where(item => item.AnalyzerVersion == IntentRunQueue.Version &&
            item.SupersededAtUtc == null && (item.Status == AnalysisStatus.Queued || item.Status == AnalysisStatus.Running) &&
            (item.LeaseUntilUtc == null || item.LeaseUntilUtc <= now))
            .OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id).Select(item => item.Id).Take(5).ToListAsync(token);
    }

    public async Task ProcessAsync(Guid id, CancellationToken stoppingToken)
    {
        var now = time.GetUtcNow();
        var lease = Guid.NewGuid();
        if (await database.AnalysisRuns.Where(item => item.Id == id && item.AnalyzerVersion == IntentRunQueue.Version &&
            item.SupersededAtUtc == null && (item.Status == AnalysisStatus.Queued || item.Status == AnalysisStatus.Running) &&
            (item.LeaseUntilUtc == null || item.LeaseUntilUtc <= now))
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, AnalysisStatus.Running)
                .SetProperty(item => item.LeaseId, lease).SetProperty(item => item.LeaseUntilUtc, now.AddMinutes(4))
                .SetProperty(item => item.StartedAtUtc, now).SetProperty(item => item.UpdatedAtUtc, now)
                .SetProperty(item => item.IntentAttempts, item => item.IntentAttempts + 1), stoppingToken) != 1)
        {
            return;
        }

        var run = await database.AnalysisRuns.AsNoTracking().SingleAsync(item => item.Id == id, stoppingToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        var token = deadline.Token;
        try
        {
            var inputs = JsonSerializer.Deserialize<IntentInputs>(run.IntentInputsJson!, IntentPolicyService.Json)!;
            var access = await ProviderAsync(run, token);
            if (access is null)
            {
                await StopAsync(run, lease, AnalysisStatus.Cancelled, "AccessRevoked", stoppingToken);
                return;
            }

            if (run.IntentAttempts > 4)
            {
                await StopAsync(run, lease, AnalysisStatus.Failed, "AttemptLimit", stoppingToken);
                return;
            }

            var work = await source.CompareAsync(access.Installation, access.Repository, access.FullName, access.PullNumber,
                run.BaseSha, run.HeadSha, access.TargetBranch, token);
            var evaluation = !work.Complete && work.Files.Count == 0 ?
                new IntentEvaluation(work, inputs, new Dictionary<string, CheckedFile>(), new Dictionary<TestSelector, TestProof>()) :
                await source.FetchEvidenceAsync(access.Installation, access.Repository, access.FullName, work, inputs, token);
            var findings = evaluator.Evaluate(evaluation, token);
            await StoreAsync(run, lease, evaluation, findings, token);
        }
        catch (GitHubAuthorizationException)
        {
            await StopAsync(run, lease, AnalysisStatus.Cancelled, "AccessRevoked", stoppingToken);
        }
        catch (GitHubUnavailableException exception) when (run.IntentAttempts < 4 && !stoppingToken.IsCancellationRequested)
        {
            var retry = time.GetUtcNow() + (exception.RetryAfter ?? TimeSpan.FromMinutes(run.IntentAttempts));
            await StopAsync(run, lease, AnalysisStatus.Queued, null, stoppingToken, retry);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            await StopAsync(run, lease, AnalysisStatus.Failed, "TimeLimit", stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("IntentLock run {AnalysisRunId} failed with {ErrorType}", run.Id, exception.GetType().Name);
            await StopAsync(run, lease, AnalysisStatus.Failed, "ProcessingError", stoppingToken);
        }
    }

    private async Task StoreAsync(AnalysisRun run, Guid lease, IntentEvaluation evaluation,
        IReadOnlyList<IntentFinding> findings, CancellationToken token)
    {
        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(run.RepositoryId), token);
        var tracked = await database.AnalysisRuns.SingleOrDefaultAsync(item => item.Id == run.Id &&
            item.LeaseId == lease && item.SupersededAtUtc == null && item.Status == AnalysisStatus.Running, token);
        if (tracked is null)
        {
            return;
        }

        if (await ProviderAsync(run, token) is null)
        {
            tracked.Status = AnalysisStatus.Cancelled;
            tracked.IntentVerdict = "AccessRevoked";
        }
        else
        {
            PersistFindings(database, run, evaluation, findings);
            PersistVerifiedTests(database, run, evaluation.Tests);
            tracked.MergeBaseSha = evaluation.Work.MergeBaseSha;
            tracked.IntentEvidenceJson = Evidence(evaluation);
            var incomplete = findings.Any(item => item.Category == FindingCategory.IncompleteVerification);
            tracked.Status = incomplete ? AnalysisStatus.Partial : AnalysisStatus.Completed;
            tracked.IntentVerdict = findings.Any(item => item.OverrideId is null &&
                    item.Category == FindingCategory.ConfirmedViolation) ? "Blocked" :
                incomplete ? "Incomplete" : findings.Any(item => item.OverrideId is null &&
                    item.Category == FindingCategory.PotentialImpact) ? "Review" : "Passed";
        }

        tracked.LeaseId = null;
        tracked.LeaseUntilUtc = null;
        tracked.FinishedAtUtc = time.GetUtcNow();
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    internal static void PersistFindings(ApplicationDbContext database, AnalysisRun run, IntentEvaluation evaluation,
        IReadOnlyList<IntentFinding> findings)
    {
            foreach (var item in findings)
            {
                database.AnalysisFindings.Add(new AnalysisFinding
                {
                    WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, AnalysisRunId = run.Id,
                    Engine = "IntentLock", RuleKey = item.RuleId, Category = item.Category, Severity = item.Severity,
                    Confidence = item.Category switch
                    {
                        FindingCategory.ConfirmedViolation => FindingConfidence.Confirmed,
                        FindingCategory.PotentialImpact => FindingConfidence.Medium,
                        _ => FindingConfidence.Unknown
                    },
                    Path = item.Path, Line = item.Line, BaseSha = evaluation.Work.MergeBaseSha, HeadSha = run.HeadSha,
                    Summary = item.Explanation, EvidenceJson = JsonSerializer.Serialize(new { detail = item.Evidence }),
                    Remediation = item.Remediation, OverrideId = item.OverrideId,
                    DetectionStatus = item.OverrideId is not null ? "Overridden" : item.Category switch
                    {
                        FindingCategory.ConfirmedViolation => "Confirmed",
                        FindingCategory.PotentialImpact => "Potential",
                        _ => "Unknown"
                    }
                });
            }

    }

    internal static string Evidence(IntentEvaluation evaluation) => JsonSerializer.Serialize(new
            {
                comparisonComplete = evaluation.Work.Complete,
                files = evaluation.Work.Files.Where(item => IntentValidation.CanonicalPath(item.Path)).Select(item => new
                {
                    item.Path,
                    previousPath = IntentValidation.CanonicalPath(item.PreviousPath) ? item.PreviousPath : null,
                    item.Status
                }),
                tests = evaluation.Tests.Select(pair => new { pair.Key, pair.Value })
            }, IntentPolicyService.Json);

    internal static void PersistVerifiedTests(ApplicationDbContext database, AnalysisRun run,
        IReadOnlyDictionary<TestSelector, TestProof> tests)
    {
        var verified = tests.Where(pair => pair.Value.Status is "pass" or "fail" &&
            pair.Value.RunId is > 0 && pair.Value.Attempt is > 0 && pair.Value.JobId is > 0);
        foreach (var group in verified.GroupBy(pair => (Run: pair.Value.RunId!.Value, Attempt: pair.Value.Attempt!.Value)))
        {
            var testRun = new RegressionTestRun
            {
                WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, AnalysisRunId = run.Id,
                GitHubWorkflowId = group.First().Key.WorkflowId, GitHubRunId = group.Key.Run, Attempt = group.Key.Attempt,
                TestedSha = run.HeadSha,
                Conclusion = group.Any(pair => pair.Value.Status == "fail") ? CheckConclusion.Failure : CheckConclusion.Success
            };
            database.RegressionTestRuns.Add(testRun);
            foreach (var (selector, proof) in group.DistinctBy(pair => pair.Value.JobId))
            {
                database.RegressionTestResults.Add(new RegressionTestResult
                {
                    WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, RegressionTestRunId = testRun.Id,
                    GitHubJobId = proof.JobId!.Value, JobName = selector.Job,
                    Conclusion = proof.Status == "fail" ? CheckConclusion.Failure : CheckConclusion.Success,
                    ArtifactJson = proof.Artifact is null ? null : JsonSerializer.Serialize(proof.Artifact, IntentPolicyService.Json)
                });
            }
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
         select new Provider(installation.GitHubInstallationId, repository.GitHubRepositoryId, repository.FullName,
            pull.Number, pull.BaseBranch))
        .SingleOrDefaultAsync(token);

    private Task<int> StopAsync(AnalysisRun run, Guid lease, AnalysisStatus status, string? verdict,
        CancellationToken token, DateTimeOffset? retry = null)
    {
        var now = time.GetUtcNow();
        return database.AnalysisRuns.Where(item => item.Id == run.Id && item.LeaseId == lease && item.SupersededAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, status)
                .SetProperty(item => item.IntentVerdict, verdict).SetProperty(item => item.LeaseId, (Guid?)null)
                .SetProperty(item => item.LeaseUntilUtc, retry).SetProperty(item => item.UpdatedAtUtc, now)
                .SetProperty(item => item.FinishedAtUtc, status == AnalysisStatus.Queued ? null : now), token);
    }

    private sealed record Provider(long Installation, long Repository, string FullName, int PullNumber, string? TargetBranch);
}
