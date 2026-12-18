using System.Text.Json;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Application.Pipeline;
using DevShield.Domain;
using DevShield.Infrastructure.IntentLock;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DevShield.Infrastructure.Pipeline;

public sealed class PipelineCheckPublisher(ApplicationDbContext database, IGitHubGateway github, IPipelineCheckGateway gateway,
    IConfiguration configuration, TimeProvider time, ILogger<PipelineCheckPublisher> logger)
{
    private IQueryable<AnalysisRun> Pending(DateTimeOffset now) => database.AnalysisRuns.Where(run =>
        run.AnalyzerVersion == PipelineQueue.Version && run.SupersededAtUtc == null && run.Status != AnalysisStatus.Queued &&
        (run.CheckState == "Pending" || run.CheckState == "Retry") &&
        (run.CheckRetryAtUtc == null || run.CheckRetryAtUtc <= now));

    public Task<List<Guid>> DueAsync(CancellationToken token) => Pending(time.GetUtcNow()).AsNoTracking()
        .OrderBy(run => run.UpdatedAtUtc).ThenBy(run => run.Id).Select(run => run.Id).Take(12).ToListAsync(token);

    // A configured pilot replaces the global default. Use the workspace-owned connection
    // ID so another installation of the same GitHub repository cannot opt itself in.
    private bool CanPublish(Guid repositoryId)
    {
        var pilot = configuration["Checks:AutomaticRepositoryId"];
        if (pilot is null) return configuration.GetValue("Checks:Enabled", true);
        return Guid.TryParseExact(pilot, "D", out var selected) && selected != Guid.Empty && selected == repositoryId;
    }

    // Operator-only command. Never enqueue a general retry or start the background workers.
    public async Task<bool> PublishOnceAsync(Guid id, long githubRepositoryId, int number, string baseSha,
        string headSha, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("Checks:Enabled") || ReportOrigin() is not { } origin ||
            githubRepositoryId <= 0 || number <= 0 || baseSha.Length != 40 || headSha.Length != 40)
            return false;

        var candidate = database.AnalysisRuns.Where(r => r.Id == id && r.AnalyzerVersion == PipelineQueue.Version &&
            r.SupersededAtUtc == null && r.CheckState == "Disabled" && r.HeadSha == headSha && r.BaseSha == baseSha &&
            (r.Status == AnalysisStatus.Completed || r.Status == AnalysisStatus.Partial) &&
            r.FinishedAtUtc != null && r.PipelineSummaryJson != null && r.PipelineInputsJson != null &&
            database.DevelopmentIntents.Any(i => i.Id == r.DevelopmentIntentId && i.WorkspaceId == r.WorkspaceId &&
                i.RepositoryId == r.RepositoryId && i.PullRequestId == r.PullRequestId &&
                i.Status == IntentStatus.Active && i.ApprovedByUserId != null && i.ApprovedAtUtc != null));
        var repository = await candidate.Select(r => (Guid?)r.RepositoryId).SingleOrDefaultAsync(token);
        if (repository is null || !CanPublish(repository.Value)) return false;

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repository.Value), token);
        var run = await candidate.SingleOrDefaultAsync(r => r.RepositoryId == repository.Value, token);
        if (run is null) return false;
        var inputs = JsonSerializer.Deserialize<PipelineInputs>(run.PipelineInputsJson!, PipelineQueue.Json)!;
        var provider = await PipelineRepository.AccessAsync(database, run, inputs.TargetBranch, token);
        if (provider is null || provider.Repository != githubRepositoryId || provider.PullNumber != number ||
            PipelineQueue.View(run).Summary is not { Risk: not null, RegressionStatus: not "Pending" } ||
            await database.PullRequests.AnyAsync(p => p.WorkspaceId == run.WorkspaceId && p.RepositoryId == run.RepositoryId &&
                p.ClosedAtUtc == null && p.HeadSha == headSha && p.Id != run.PullRequestId, token) ||
            !await IsCurrentAsync(provider, run, inputs, token)) return false;

        await SendAsync(run, provider, origin, token);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return run.CheckState == "Published";
    }

    private async Task<bool> IsCurrentAsync(PipelineRepository.Provider provider, AnalysisRun run, PipelineInputs inputs,
        CancellationToken token)
    {
        var remote = await github.PullAsync(provider.Installation, provider.FullName, provider.PullNumber, token);
        return remote.HeadRepositoryId == provider.Repository && remote.State == "open" && !remote.Draft &&
            remote.HeadSha == run.HeadSha && remote.BaseSha == run.BaseSha && remote.BaseBranch == inputs.TargetBranch;
    }

    public async Task PublishAsync(Guid id, CancellationToken token)
    {
        var repositoryId = await Pending(time.GetUtcNow()).AsNoTracking().Where(item => item.Id == id)
            .Select(item => (Guid?)item.RepositoryId).SingleOrDefaultAsync(token);
        if (repositoryId is null)
        {
            return;
        }

        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repositoryId.Value), token);
        var run = await Pending(time.GetUtcNow()).SingleOrDefaultAsync(item => item.Id == id, token);
        if (run is null)
        {
            return;
        }

        var inputs = JsonSerializer.Deserialize<PipelineInputs>(run.PipelineInputsJson!, PipelineQueue.Json)!;
        var provider = await PipelineRepository.AccessAsync(database, run, inputs.TargetBranch, token);
        if (provider is null)
        {
            run.CheckState = "Superseded";
        }
        else if (!CanPublish(run.RepositoryId) || ReportOrigin() is not { } origin)
        {
            run.CheckState = "Disabled";
        }
        else
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(25));
            try
            {
                if (!await IsCurrentAsync(provider, run, inputs, deadline.Token))
                {
                    run.CheckState = "Superseded";
                }
                else
                {
                    await SendAsync(run, provider, origin, deadline.Token);
                }
            }
            catch (GitHubAuthorizationException)
            {
                Fail(run, null);
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                logger.LogWarning("Check publishing for analysis {AnalysisId} encountered {ErrorType}", id, exception.GetType().Name);
                Fail(run, (exception as GitHubUnavailableException)?.RetryAfter);
            }
        }

        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    private async Task SendAsync(AnalysisRun run, PipelineRepository.Provider provider, Uri origin, CancellationToken token)
    {
        var row = await database.GitHubCheckRuns.SingleOrDefaultAsync(item => item.WorkspaceId == run.WorkspaceId &&
            item.RepositoryId == run.RepositoryId && item.HeadSha == run.HeadSha && item.Engine == "DevShield", token);
        var ambiguous = await database.PullRequests.AsNoTracking().AnyAsync(item => item.WorkspaceId == run.WorkspaceId &&
            item.RepositoryId == run.RepositoryId && item.HeadSha == run.HeadSha && item.Id != run.PullRequestId &&
            item.ClosedAtUtc == null, token);
        var report = PipelineQueue.View(run);
        var risk = report.Summary?.Risk;
        var waiting = run.Status == AnalysisStatus.Partial && report.Summary?.RegressionStatus == "Pending" && risk?.HasRequiredViolation == false;
        var running = (run.Status == AnalysisStatus.Running || waiting) && !ambiguous;
        var conclusion = running ? null : ambiguous ? "failure" : Conclusion(run.Status, risk);
        var annotations = conclusion is "failure" && !ambiguous
            ? await AnnotationsAsync(run, token) : [];
        var reportUrl = ambiguous ? origin.AbsoluteUri :
            new Uri(origin, $"/app/analyses/{run.Id}?workspaceId={run.WorkspaceId}").AbsoluteUri;
        var summary = ambiguous ? "Multiple open pull requests share this commit. Required verification needs a separate head per pull request." :
            waiting ? "Waiting for the approved GitHub Actions workflow at this head commit." :
            running ? "DevShield is evaluating the approved intent, change impact, and required regression evidence." :
            risk is null ? $"Analysis {run.Status}. Required verification is incomplete." :
            $"Analysis {run.Status}. IntentLock {(risk.HasRequiredViolation ? "violations found" : risk.Verdict(run.Status))}. Risk {risk.Level}. Confirmed violations {risk.Confirmed}. Potential impacts {risk.Potential}. " +
            $"Informational findings {risk.Informational}. Incomplete findings {risk.Incomplete}. " +
            $"Trusted tests {report.Summary?.RegressionStatus ?? "Not verified"}. " +
            $"Required verification {(risk.RequiredVerificationPassed ? "passed" : risk.RequiredVerificationComplete ? "failed" : "incomplete")}.";
        if (risk is not null && !ambiguous && !running)
        {
            summary += await FindingBreakdownAsync(run, token);
        }

        // GitHub can retain a completed check's conclusion when asked to reopen it.
        // Give each evaluation its own retry key. Keep an unfinished check when a
        // workflow observation supersedes the waiting analysis on the same head.
        var prefix = $"devshield:{provider.Repository}:{run.HeadSha}";
        var reuse = row is not null && (row.AnalysisRunId == run.Id || row.Conclusion is null);
        var checkId = await gateway.PublishAsync(new PipelineCheck(provider.Installation, provider.Repository, provider.FullName,
            run.HeadSha, $"{prefix}:{run.Id:N}", reportUrl,
            running ? "in_progress" : "completed", conclusion, summary, annotations, reuse ? row!.GitHubCheckRunId : null,
            reuse ? $"{prefix}:{row!.AnalysisRunId:N}" : null), token);

        if (row is null)
        {
            row = new GitHubCheckRun
            {
                WorkspaceId = run.WorkspaceId, RepositoryId = run.RepositoryId, AnalysisRunId = run.Id,
                HeadSha = run.HeadSha, Engine = "DevShield"
            };
            database.GitHubCheckRuns.Add(row);
        }

        row.AnalysisRunId = run.Id;
        row.GitHubCheckRunId = checkId;
        row.Conclusion = conclusion is null ? null : Enum.Parse<CheckConclusion>(conclusion, ignoreCase: true);
        run.CheckState = running ? "InProgress" : "Published";
        run.CheckRetryAtUtc = null;
    }

    private async Task<string> FindingBreakdownAsync(AnalysisRun run, CancellationToken token)
    {
        var evidence = await database.AnalysisFindings.AsNoTracking().Where(item => item.WorkspaceId == run.WorkspaceId &&
            item.RepositoryId == run.RepositoryId && item.AnalysisRunId == run.Id && item.OverrideId == null &&
            (item.Category == FindingCategory.ConfirmedViolation || item.Category == FindingCategory.PotentialImpact))
            .GroupBy(item => new { item.Engine, item.Category, item.Severity })
            .Select(group => new { group.Key.Engine, group.Key.Category, group.Key.Severity, Count = group.Count() })
            .OrderBy(item => item.Category).ThenByDescending(item => item.Severity).ThenBy(item => item.Engine)
            .Take(12).ToListAsync(token);
        return evidence.Count == 0 ? "" : "\n\n" + string.Join("\n", evidence.Select(item =>
            $"- {item.Engine} · {item.Severity} · {item.Category} · {item.Count}"));
    }

    private string Conclusion(AnalysisStatus status, PipelineRisk? risk) => status switch
    {
        AnalysisStatus.Cancelled => "cancelled",
        AnalysisStatus.Failed => "failure",
        _ when risk?.RequiredVerificationPassed != true => "failure",
        _ when status == AnalysisStatus.Partial || risk.Incomplete > 0 =>
            configuration.GetValue<bool>("Checks:FailOnIncompleteImpact") ? "failure" : "neutral",
        _ => "success"
    };

    private async Task<CheckAnnotation[]> AnnotationsAsync(AnalysisRun run, CancellationToken token)
    {
        var candidates = await database.AnalysisFindings.AsNoTracking().Where(item => item.WorkspaceId == run.WorkspaceId &&
            item.RepositoryId == run.RepositoryId && item.AnalysisRunId == run.Id && item.HeadSha == run.HeadSha &&
            item.Engine == "IntentLock" && item.Category == FindingCategory.ConfirmedViolation && item.OverrideId == null &&
            item.Path != null && item.Line > 0 && (item.Summary == "The changed path is outside approved scope." ||
                item.Summary == "The pull request touches a protected path."))
            .OrderByDescending(item => item.Severity).ThenBy(item => item.Id).Take(50)
            .Select(item => new { item.Path, item.Line, item.Summary }).ToListAsync(token);

        // Only path findings use parsed head-side diff line numbers.
        return candidates.Where(item => IntentValidation.CanonicalPath(item.Path))
            .Select(item => new CheckAnnotation(item.Path!, item.Line!.Value, "failure", item.Summary))
            .Distinct().Take(20).ToArray();
    }

    private void Fail(AnalysisRun run, TimeSpan? delay)
    {
        run.CheckAttempts++;
        run.CheckState = run.CheckAttempts >= 6 ? "Failed" : "Retry";
        run.CheckRetryAtUtc = run.CheckState == "Retry"
            ? time.GetUtcNow() + (delay ?? TimeSpan.FromMinutes(Math.Pow(2, run.CheckAttempts - 1))) : null;
    }

    private Uri? ReportOrigin() => Uri.TryCreate(configuration["PublicAppUrl"] is { Length: > 0 } configured ? configured : configuration["GitHub:PublicOrigin"], UriKind.Absolute, out var value) &&
        value.Scheme == Uri.UriSchemeHttps && value.PathAndQuery == "/" && value.UserInfo.Length == 0 && value.Fragment.Length == 0
            ? value : null;
}
