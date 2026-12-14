using System.Text.Json;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.Pipeline;

public sealed class PipelineQueries(ApplicationDbContext database, TimeProvider time)
{
    private IQueryable<AnalysisRun> Visible(Guid user, Guid workspace) =>
        from run in database.AnalysisRuns.AsNoTracking()
        join repository in new RepositoryCatalog(database).VisibleRepositories(user, workspace)
            on run.RepositoryId equals repository.Id
        where run.WorkspaceId == workspace && run.AnalyzerVersion == PipelineQueue.Version
        select run;

    public async Task<PullDetails?> PullAsync(Guid user, Guid workspace, Guid id, CancellationToken token) =>
        await (from pull in database.PullRequests.AsNoTracking()
               join repository in new RepositoryCatalog(database).VisibleRepositories(user, workspace)
                   on pull.RepositoryId equals repository.Id
               where pull.Id == id && pull.WorkspaceId == workspace
               select new PullDetails(pull.Id, pull.RepositoryId, pull.Number, pull.Title, pull.BaseBranch, pull.BaseSha,
                   pull.HeadSha, pull.ClosedAtUtc, database.AnalysisRuns.Where(run => run.WorkspaceId == workspace &&
                       run.RepositoryId == pull.RepositoryId && run.PullRequestId == pull.Id &&
                       run.AnalyzerVersion == PipelineQueue.Version && run.SupersededAtUtc == null &&
                       run.HeadSha == pull.HeadSha && run.BaseSha == pull.BaseSha)
                       .OrderByDescending(run => run.CreatedAtUtc).Select(run => (Guid?)run.Id).FirstOrDefault()))
            .SingleOrDefaultAsync(token);

    public async Task<PipelineReport?> GetAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var row = await (from run in Visible(user, workspace)
                         join catalog in database.Repositories on run.RepositoryId equals catalog.Id
                         join pull in database.PullRequests on run.PullRequestId equals pull.Id
                         where run.Id == id && catalog.WorkspaceId == workspace && pull.WorkspaceId == workspace &&
                             pull.RepositoryId == catalog.Id
                         select new
                         {
                             Run = run, catalog.FullName, pull.Number, pull.Title,
                             Conclusion = database.GitHubCheckRuns.Where(check => check.AnalysisRunId == run.Id &&
                                 check.WorkspaceId == workspace && check.RepositoryId == run.RepositoryId &&
                                 check.HeadSha == run.HeadSha && check.Engine == "DevShield")
                                 .Select(check => check.Conclusion).FirstOrDefault()
                         }).SingleOrDefaultAsync(token);
        return row is null ? null : PipelineQueue.View(row.Run) with
        {
            RepositoryFullName = row.FullName, PullRequestNumber = row.Number, PullRequestTitle = row.Title,
            CheckConclusion = row.Conclusion
        };
    }

    public async Task<Page<PipelineReport>> ListAsync(Guid user, Guid workspace, Guid? repo, Guid? cursor, int limit,
        CancellationToken token, bool includeSuperseded = false)
    {
        var query = Visible(user, workspace);
        if (repo is Guid repository)
        {
            query = query.Where(item => item.RepositoryId == repository);
        }

        if (cursor is Guid after)
        {
            var timestamp = await query.Where(item => item.Id == after)
                .Select(item => (DateTimeOffset?)item.CreatedAtUtc).SingleOrDefaultAsync(token);
            if (timestamp is null) return new Page<PipelineReport>([], null);
            query = query.Where(item => item.CreatedAtUtc < timestamp.Value ||
                (item.CreatedAtUtc == timestamp.Value && item.Id.CompareTo(after) < 0));
        }

        if (!includeSuperseded) query = query.Where(run => run.SupersededAtUtc == null);
        var rows = await (from run in query
                          join catalog in database.Repositories on run.RepositoryId equals catalog.Id
                          join pull in database.PullRequests on run.PullRequestId equals pull.Id
                          where catalog.WorkspaceId == workspace && pull.WorkspaceId == workspace && pull.RepositoryId == catalog.Id
                          orderby run.CreatedAtUtc descending, run.Id descending
                          select new { Run = run, catalog.FullName, pull.Number, pull.Title }).Take(limit + 1).ToListAsync(token);
        var items = rows.Take(limit).Select(row => PipelineQueue.View(row.Run) with
        {
            RepositoryFullName = row.FullName, PullRequestNumber = row.Number, PullRequestTitle = row.Title
        }).ToArray();
        return new Page<PipelineReport>(items, rows.Count > limit ? items[^1].Id : null);
    }

    public async Task<Page<PipelineFinding>?> FindingsAsync(Guid user, Guid workspace, Guid id, Guid? cursor, int limit,
        CancellationToken token)
    {
        var repository = await Visible(user, workspace).Where(run => run.Id == id)
            .Select(run => (Guid?)run.RepositoryId).SingleOrDefaultAsync(token);
        if (repository is null)
        {
            return null;
        }

        var query = database.AnalysisFindings.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository && item.AnalysisRunId == id);
        if (cursor is Guid after)
        {
            query = query.Where(item => item.Id.CompareTo(after) > 0);
        }

        var rows = await query.OrderBy(item => item.Id).Take(limit + 1)
            .Select(item => new PipelineFinding(item.Id, id, item.Engine, item.RuleKey, item.Category, item.Severity,
                item.Confidence, item.Path, item.Line, item.Summary, item.EvidenceJson, item.Remediation, item.DetectionStatus,
                item.BaseSha, item.HeadSha, item.OverrideId))
            .ToListAsync(token);
        var items = rows.Take(limit).ToArray();
        return new Page<PipelineFinding>(items, rows.Count > limit ? items[^1].Id : null);
    }

    public async Task<RegressionReport?> RegressionAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var run = await Visible(user, workspace).SingleOrDefaultAsync(item => item.Id == id, token);
        if (run is null)
        {
            return null;
        }

        var rows = await (from result in database.RegressionTestResults.AsNoTracking()
                          join test in database.RegressionTestRuns.AsNoTracking()
                            on result.RegressionTestRunId equals test.Id
                          where result.WorkspaceId == workspace && test.WorkspaceId == workspace &&
                            result.RepositoryId == run.RepositoryId && test.RepositoryId == run.RepositoryId &&
                            test.AnalysisRunId == id && test.TestedSha == run.HeadSha
                          orderby test.GitHubWorkflowId, result.JobName
                          select new { test.GitHubWorkflowId, test.GitHubRunId, test.Attempt, result.GitHubJobId, result.JobName,
                              test.TestedSha, result.Conclusion, result.ArtifactJson }).ToListAsync(token);
        var verified = rows.Select(item => new RegressionResult(item.GitHubWorkflowId, item.GitHubRunId, item.Attempt,
            item.GitHubJobId, item.JobName, item.TestedSha, item.Conclusion, item.ArtifactJson is null ? null :
                JsonSerializer.Deserialize<ApprovedArtifact>(item.ArtifactJson, PipelineQueue.Json))).ToArray();
        var inputs = JsonSerializer.Deserialize<PipelineInputs>(run.PipelineInputsJson!, PipelineQueue.Json)!;
        var required = DevShield.Analysis.IntentLock.IntentEvaluator.EffectiveRules(inputs.Intent)
            .Where(item => item.Spec.Test is not null).Select(item => item.Spec.Test!).Distinct();
        using var evidence = run.IntentEvidenceJson is null ? null : JsonDocument.Parse(run.IntentEvidenceJson);
        var observed = evidence?.RootElement.TryGetProperty("tests", out var tests) == true
            ? tests.Deserialize<TestEvidence[]>(PipelineQueue.Json) ?? [] : [];
        var verification = (from selector in required
                            let proof = observed.FirstOrDefault(item => item.Key == selector)
                            select new RegressionVerification(selector.WorkflowId, selector.Job, selector.ArtifactName,
                                proof?.Value.Status ?? "unknown", proof?.Value.Reason ?? "No trusted result was recorded."))
            .ToArray();
        return new RegressionReport(run.HeadSha, verification, verified);
    }

    public async Task<DashboardSummary?> SummaryAsync(Guid user, Guid workspace, CancellationToken token)
    {
        if (!await IsMemberAsync(user, workspace, token))
        {
            return null;
        }

        var groups = await Visible(user, workspace).Where(run => run.SupersededAtUtc == null)
            .GroupBy(run => new { run.Status, run.PipelineRiskLevel })
            .Select(group => new { group.Key.Status, group.Key.PipelineRiskLevel, Count = group.Count() }).ToListAsync(token);
        int Status(AnalysisStatus status) => groups.Where(item => item.Status == status).Sum(item => item.Count);
        int Risk(RiskLevel level) => groups.Where(item => item.PipelineRiskLevel == (int)level).Sum(item => item.Count);
        return new DashboardSummary(groups.Sum(item => item.Count), Status(AnalysisStatus.Queued), Status(AnalysisStatus.Running),
            Status(AnalysisStatus.Partial), Status(AnalysisStatus.Failed), Status(AnalysisStatus.Cancelled),
            Risk(RiskLevel.Low), Risk(RiskLevel.Medium), Risk(RiskLevel.High), Risk(RiskLevel.Critical));
    }

    public async Task<DashboardDay[]?> TrendsAsync(Guid user, Guid workspace, int days, CancellationToken token)
    {
        if (!await IsMemberAsync(user, workspace, token))
        {
            return null;
        }

        var start = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(1 - days);
        var cutoff = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var rows = await Visible(user, workspace).Where(run => run.SupersededAtUtc == null && run.CreatedAtUtc >= cutoff)
            .GroupBy(run => new { run.CreatedAtUtc.UtcDateTime.Year, run.CreatedAtUtc.UtcDateTime.Month,
                run.CreatedAtUtc.UtcDateTime.Day }).Select(group => new
            {
                group.Key.Year, group.Key.Month, group.Key.Day,
                Total = group.Count(),
                High = group.Count(run => run.PipelineRiskLevel == (int)RiskLevel.High),
                Critical = group.Count(run => run.PipelineRiskLevel == (int)RiskLevel.Critical),
                Incomplete = group.Count(run => run.Status == AnalysisStatus.Partial || run.Status == AnalysisStatus.Failed)
            }).ToListAsync(token);
        var byDay = rows.ToDictionary(row => new DateOnly(row.Year, row.Month, row.Day));
        return Enumerable.Range(0, days).Select(start.AddDays).Select(day =>
            byDay.TryGetValue(day, out var row) ? new DashboardDay(day, row.Total, row.High, row.Critical, row.Incomplete) :
                new DashboardDay(day, 0, 0, 0, 0)).ToArray();
    }

    private Task<bool> IsMemberAsync(Guid user, Guid workspace, CancellationToken token) =>
        database.WorkspaceMembers.AnyAsync(item => item.UserId == user && item.WorkspaceId == workspace, token);

    private sealed record TestEvidence(TestSelector Key, TestProof Value);
}
