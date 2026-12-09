using System.Text.Json;
using DevShield.Application;
using DevShield.Domain;
using DevShield.Infrastructure.IntentLock;
using DevShield.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.GitHub;

public sealed class GitHubWebhookProcessor(ApplicationDbContext database, InstallationService installations,
    IGitHubGateway github, IntentRunQueue intentQueue, PipelineQueue pipeline, TimeProvider time)
{
    public const int MaxAttempts = 12;

    public async Task ProcessAsync(Guid id, CancellationToken cancellationToken)
    {
        var pending = await database.WebhookDeliveries.AsNoTracking().Where(item => item.Id == id)
            .Select(item => item.EventMetadataJson).SingleOrDefaultAsync(cancellationToken);
        if (pending is null)
        {
            return;
        }

        var notice = JsonSerializer.Deserialize<WebhookNotice>(pending)!;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await IntegrationLocks.LockAsync(database, InstallationService.Key(notice.InstallationId), cancellationToken);
        var delivery = await database.WebhookDeliveries.SingleAsync(item => item.Id == id, cancellationToken);
        if (delivery.ProcessedAtUtc is not null || delivery.Attempts >= MaxAttempts ||
            delivery.NextAttemptAtUtc > time.GetUtcNow())
        {
            return;
        }

        var installation = await database.GitHubInstallations.SingleAsync(item => item.Id == delivery.GitHubInstallationId &&
            item.WorkspaceId == delivery.WorkspaceId && item.GitHubInstallationId == notice.InstallationId,
            cancellationToken);
        if (delivery.EventType is "installation" or "installation_repositories")
        {
            await installations.SynchronizeAsync(installation, cancellationToken);
        }
        else if (installation.SuspendedAtUtc is null && delivery.RepositoryId is Guid repoId)
        {
            var repo = await database.Repositories.SingleAsync(item => item.Id == repoId &&
                item.WorkspaceId == delivery.WorkspaceId && item.GitHubInstallationId == installation.Id, cancellationToken);
            if (repo.Status == RepositoryStatus.Connected)
            {
                if (delivery.EventType == "pull_request" && notice.PullNumber is int number)
                {
                    await ProjectPullAsync(installation, repo, number, cancellationToken);
                }
                else if (delivery.EventType == "workflow_run" && notice.Workflow is { } workflow)
                {
                    await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo.Id), cancellationToken);
                    await ProjectWorkflowAsync(repo, workflow, cancellationToken);
                    await database.SaveChangesAsync(cancellationToken);
                    if (workflow.Status == "completed")
                    {
                        var pulls = await database.PullRequests.Where(item => item.WorkspaceId == repo.WorkspaceId &&
                            item.RepositoryId == repo.Id && item.HeadSha == workflow.HeadSha && item.ClosedAtUtc == null)
                            .OrderByDescending(item => item.UpdatedAtUtc).Take(20).ToListAsync(cancellationToken);
                        foreach (var pull in pulls)
                        {
                            await pipeline.EnqueueLockedAsync(pull, cancellationToken);
                        }
                    }
                }
            }
        }

        delivery.ProcessedAtUtc = time.GetUtcNow();
        delivery.FailureCode = null;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ProjectPullAsync(GitHubInstallation installation, Repository repository, int number,
        CancellationToken cancellationToken)
    {
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repository.Id), cancellationToken);
        var remote = await github.PullAsync(installation.GitHubInstallationId, repository.FullName, number, cancellationToken);
        var pull = await database.PullRequests.SingleOrDefaultAsync(item => item.WorkspaceId == repository.WorkspaceId &&
            item.RepositoryId == repository.Id && item.Number == number, cancellationToken);
        if (remote.HeadRepositoryId != repository.GitHubRepositoryId || remote.State != "open" || remote.Draft)
        {
            if (pull is not null)
            {
                pull.ClosedAtUtc = time.GetUtcNow();
                await intentQueue.InvalidateLockedAsync(pull, cancellationToken);
                await pipeline.InvalidateLockedAsync(pull, cancellationToken);
            }

            return;
        }
        if (pull is null)
        {
            pull = new PullRequest
            {
                WorkspaceId = repository.WorkspaceId, RepositoryId = repository.Id, Number = number,
                Title = remote.Title, BaseSha = remote.BaseSha, HeadSha = remote.HeadSha
            };
            database.PullRequests.Add(pull);
        }

        pull.Title = remote.Title;
        pull.BaseSha = remote.BaseSha;
        pull.HeadSha = remote.HeadSha;
        pull.BaseBranch = remote.BaseBranch;
        pull.ClosedAtUtc = null;
        await pipeline.EnqueueLockedAsync(pull, cancellationToken);
    }

    private async Task ProjectWorkflowAsync(Repository repository, WebhookWorkflow workflow,
        CancellationToken cancellationToken)
    {
        var rows = database.Set<WorkflowRunObservation>();
        var observation = await rows.SingleOrDefaultAsync(item => item.RepositoryId == repository.Id &&
            item.ProviderRunId == workflow.RunId && item.Attempt == workflow.Attempt, cancellationToken);
        if (observation is null)
        {
            observation = new WorkflowRunObservation
            {
                WorkspaceId = repository.WorkspaceId, RepositoryId = repository.Id, ProviderRunId = workflow.RunId,
                Attempt = workflow.Attempt, HeadSha = workflow.HeadSha, Status = workflow.Status
            };
            rows.Add(observation);
        }
        else if (observation.HeadSha != workflow.HeadSha || observation.ProviderUpdatedAtUtc > workflow.UpdatedAtUtc ||
            (observation.Status == "completed" && workflow.Status != "completed"))
        {
            return;
        }

        observation.WorkflowId = workflow.WorkflowId;
        observation.Status = workflow.Status;
        observation.Conclusion = workflow.Conclusion;
        observation.ProviderUpdatedAtUtc = workflow.UpdatedAtUtc.ToUniversalTime();
    }
}
