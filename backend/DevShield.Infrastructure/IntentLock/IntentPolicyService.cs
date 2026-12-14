using System.Text.Json;
using DevShield.Analysis.IntentLock;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.IntentLock;

public sealed class IntentPolicyService(ApplicationDbContext database, IRepositoryCatalogService catalog,
    IntentRunQueue queue, TimeProvider time, IIntentApproval approval, PipelineQueue? pipeline = null)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Task<AnalysisRun> QueuePolicyChangeAsync(PullRequest pull, CancellationToken token) => pipeline is null
        ? queue.EnqueueLockedAsync(pull, token)
        : pipeline.EnqueueLockedAsync(pull, token);

    public async Task<bool> HasAccessAsync(Guid user, Guid workspace, Guid repo, bool reviewer, CancellationToken token)
    {
        if (await catalog.FindAsync(user, workspace, repo, token) is null)
        {
            return false;
        }

        return !reviewer || await database.WorkspaceMembers.AnyAsync(item => item.WorkspaceId == workspace &&
            item.UserId == user && (item.Role == WorkspaceRole.Reviewer || item.Role == WorkspaceRole.Owner), token);
    }

    public async Task<IReadOnlyList<IntentView>?> ListIntentsAsync(Guid user, Guid workspace, Guid repo,
        Guid? before, int limit, CancellationToken token)
    {
        if (!await HasAccessAsync(user, workspace, repo, false, token))
        {
            return null;
        }

        var rows = database.DevelopmentIntents.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repo);
        if (before is Guid cursor)
        {
            rows = rows.Where(item => item.Id.CompareTo(cursor) < 0);
        }

        return (await rows.OrderByDescending(item => item.Id).Take(limit).ToListAsync(token))
            .Select(ToIntent).ToArray();
    }

    public async Task<IntentView?> GetIntentAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var intent = await FindIntentAsync(workspace, id, token);
        return intent is not null && await HasAccessAsync(user, workspace, intent.RepositoryId, false, token)
            ? ToIntent(intent) : null;
    }

    public async Task<IReadOnlyList<IntentPullView>?> ListPullsAsync(Guid user, Guid workspace, Guid repo,
        int? before, int limit, CancellationToken token)
    {
        if (!await HasAccessAsync(user, workspace, repo, false, token))
        {
            return null;
        }

        var rows = database.PullRequests.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repo && item.ClosedAtUtc == null);
        if (before is int number)
        {
            rows = rows.Where(item => item.Number < number);
        }

        return await rows.OrderByDescending(item => item.Number).Take(limit).Select(item =>
            new IntentPullView(item.Id, item.Number, item.Title, item.BaseBranch, item.HeadSha)).ToListAsync(token);
    }

    public async Task<IntentView?> WriteIntentAsync(Guid user, Guid workspace, Guid repo, Guid? previousId,
        WriteIntent value, CancellationToken token)
    {
        IntentValidation.Validate(value);
        if (previousId is Guid id)
        {
            repo = await database.DevelopmentIntents.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
                item.Id == id).Select(item => item.RepositoryId).SingleOrDefaultAsync(token);
        }

        if (!await HasAccessAsync(user, workspace, repo, false, token))
        {
            return null;
        }

        var fetchedAt = time.GetUtcNow();
        var remote = value.PullRequestNumber is int number
            ? await approval.ReviewAsync(user, workspace, repo, number, value.TargetBranch, null, token) : null;
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo), token);
        if (!await HasAccessAsync(user, workspace, repo, false, token))
        {
            return null;
        }

        var previous = previousId is Guid prior ? await FindIntentAsync(workspace, prior, token) : null;
        if (previous is not null)
        {
            if (previous.Status == IntentStatus.Active)
            {
                if (await database.DevelopmentIntents.AnyAsync(i => i.WorkspaceId == workspace && i.RepositoryId == repo &&
                    i.IntentKey == previous.IntentKey && i.Status == IntentStatus.Draft, token))
                    throw new IntentConflictException("Edit the pending draft or archive it first.");
            }
            else await RequireLatestAsync(previous, token);
            await RequireAuthorOrReviewerAsync(user, previous, token);
            if (previous.Status is not (IntentStatus.Draft or IntentStatus.Active))
            {
                throw new IntentConflictException("This revision is read-only.");
            }
        }

        var pull = value.PullRequestId ?? previous?.PullRequestId;
        if (remote is not null)
        {
            var existing = await database.PullRequests.SingleOrDefaultAsync(p => p.WorkspaceId == workspace &&
                p.RepositoryId == repo && p.Number == remote.Number, token);
            if (existing is null)
            {
                existing = new PullRequest { WorkspaceId = workspace, RepositoryId = repo, Number = remote.Number,
                    Title = remote.Title, BaseSha = remote.BaseSha, HeadSha = remote.HeadSha, BaseBranch = remote.BaseBranch };
                database.PullRequests.Add(existing);
            }
            else if (existing.UpdatedAtUtc > fetchedAt || existing.ClosedAtUtc is not null ||
                existing.BaseBranch != remote.BaseBranch || existing.BaseSha != remote.BaseSha || existing.HeadSha != remote.HeadSha)
                throw new IntentConflictException("The pull request changed. Sync it from GitHub and retry.");
            pull = existing.Id;
        }
        else await ValidatePullAsync(workspace, repo, pull, token);
        var row = NewVersion(workspace, repo, user, previous, value, pull);
        if (previous?.Status == IntentStatus.Active)
            row.Revision = 1 + await database.DevelopmentIntents.Where(i => i.WorkspaceId == workspace &&
                i.RepositoryId == repo && i.IntentKey == previous.IntentKey).MaxAsync(i => i.Revision, token);
        // A proposed edit cannot remove the currently approved policy.
        if (previous?.Status == IntentStatus.Draft)
        {
            previous.Status = IntentStatus.Superseded;
            Audit(user, workspace, repo, previous.Id, "intent.superseded", new { replacement = row.Id });
        }

        database.DevelopmentIntents.Add(row);
        Audit(user, workspace, repo, row.Id, "intent.version", new { row.IntentKey, row.Revision, row.PullRequestId });
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return ToIntent(row);
    }

    public async Task<IntentView?> LinkAsync(Guid user, Guid workspace, Guid id, Guid pull, CancellationToken token)
    {
        if (pull == Guid.Empty)
        {
            throw new IntentValidationException("Provide a pull request ID.");
        }

        var old = await GetIntentAsync(user, workspace, id, token);
        if (old is null)
        {
            return null;
        }

        if (old.Definition is null)
        {
            throw new IntentConflictException("Update the legacy intent with a supported definition first.");
        }

        var selected = await FindPullAsync(workspace, old.RepositoryId, pull, token);
        if (selected is not { ClosedAtUtc: null, BaseBranch: { } branch })
            throw new IntentConflictException("Select an open pull request with a known target.");
        return await WriteIntentAsync(user, workspace, old.RepositoryId, id,
            new WriteIntent(old.Title, old.Description, branch, old.Definition, pull, old.IssueNumber), token);
    }

    public async Task<IntentView?> ChangeStatusAsync(Guid user, Guid workspace, Guid id, IntentStatus status,
        CancellationToken token)
    {
        var initial = await database.DevelopmentIntents.AsNoTracking().SingleOrDefaultAsync(
            item => item.WorkspaceId == workspace && item.Id == id, token);
        if (initial is null || !await HasAccessAsync(user, workspace, initial.RepositoryId,
            status is IntentStatus.Active or IntentStatus.Completed, token))
        {
            return null;
        }

        GitHubPullInfo? reviewed = null;
        if (status == IntentStatus.Active && initial.Status != status)
        {
            if (initial.Status != IntentStatus.Draft || initial.PullRequestId is not Guid linked ||
                await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(p => p.WorkspaceId == workspace &&
                    p.RepositoryId == initial.RepositoryId && p.Id == linked, token) is not { ClosedAtUtc: null } candidate ||
                ToIntent(initial).Definition is not { } definition)
                throw new IntentConflictException("Link an eligible open PR before activation.");
            IntentValidation.Validate(new WriteIntent(initial.Title!, initial.Rationale, initial.TargetBranch!, definition, linked, initial.IssueNumber));
            reviewed = await approval.ReviewAsync(user, workspace, initial.RepositoryId, candidate.Number,
                initial.TargetBranch!, definition, token);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(initial.RepositoryId), token);
        if (!await HasAccessAsync(user, workspace, initial.RepositoryId,
            status is IntentStatus.Active or IntentStatus.Completed, token))
        {
            return null;
        }

        var row = await FindIntentAsync(workspace, id, token) ?? throw new IntentConflictException("Intent no longer exists.");
        if (row.Status == status)
        {
            return ToIntent(row);
        }

        var pull = row.PullRequestId is Guid pullId ? await FindPullAsync(workspace, row.RepositoryId, pullId, token) : null;
        var affected = new HashSet<Guid>();
        if (status == IntentStatus.Active)
        {
            await RequireLatestAsync(row, token);
            if (row.Status != IntentStatus.Draft || row.DefinitionJson is null || pull is null ||
                pull.ClosedAtUtc is not null || reviewed is null || reviewed.HeadSha != pull.HeadSha ||
                reviewed.BaseSha != pull.BaseSha || !string.Equals(row.TargetBranch, pull.BaseBranch, StringComparison.Ordinal))
            {
                throw new IntentConflictException("Sync the pull request and activate a current draft targeting its base branch.");
            }

            var previous = await database.DevelopmentIntents.Where(item => item.WorkspaceId == workspace &&
                item.RepositoryId == row.RepositoryId && item.Status == IntentStatus.Active &&
                (item.PullRequestId == pull.Id || item.IntentKey == row.IntentKey)).ToListAsync(token);
            foreach (var active in previous)
            {
                active.Status = IntentStatus.Superseded;
                if (active.PullRequestId is Guid previousPull)
                {
                    affected.Add(previousPull);
                }
                Audit(user, workspace, row.RepositoryId, active.Id, "intent.superseded", new { replacement = row.Id });
            }

            row.ApprovedByUserId = user;
            row.ApprovedAtUtc = time.GetUtcNow();
        }
        else if (status == IntentStatus.Completed && row.Status != IntentStatus.Active)
        {
            throw new IntentConflictException("Only an active intent can be completed.");
        }
        else if (status == IntentStatus.Archived)
        {
            await RequireAuthorOrReviewerAsync(user, row, token);
            if (row.Status is not (IntentStatus.Draft or IntentStatus.Completed or IntentStatus.Cancelled))
                throw new IntentConflictException("Complete an active intent before archiving it.");
        }
        else if (status == IntentStatus.Cancelled)
        {
            await RequireAuthorOrReviewerAsync(user, row, token);
            if (row.Status == IntentStatus.Active && !await HasAccessAsync(user, workspace, row.RepositoryId, true, token))
            {
                throw new GitHubAuthorizationException();
            }

            if (row.Status is not (IntentStatus.Draft or IntentStatus.Active))
            {
                throw new IntentConflictException("Only a draft or active intent can be cancelled.");
            }
        }

        var oldStatus = row.Status;
        row.Status = status;
        Audit(user, workspace, row.RepositoryId, row.Id, $"intent.{status.ToString().ToLowerInvariant()}",
            new { row.Revision, row.PullRequestId });
        await database.SaveChangesAsync(token);
        if (pull is not null && (status == IntentStatus.Active || oldStatus == IntentStatus.Active))
        {
            affected.Add(pull.Id);
        }

        foreach (var affectedId in affected)
        {
            var affectedPull = await FindPullAsync(workspace, row.RepositoryId, affectedId, token);
            if (affectedPull is { ClosedAtUtc: null })
            {
                await QueuePolicyChangeAsync(affectedPull, token);
            }
        }

        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return ToIntent(row);
    }

    public async Task<IReadOnlyList<RuleView>?> ListRulesAsync(Guid user, Guid workspace, Guid repo, CancellationToken token)
    {
        return await HasAccessAsync(user, workspace, repo, false, token)
            ? (await IntentRunQueue.CurrentRules(database, workspace, repo).Where(item => !item.IsDeleted && item.Title != null)
                .OrderBy(item => item.RuleKey).ToListAsync(token)).Select(ToRule).ToArray() : null;
    }

    public async Task<RuleView?> WriteRuleAsync(Guid user, Guid workspace, Guid repo, Guid? previousId,
        WriteRule? value, CancellationToken token)
    {
        if (value is not null)
        {
            IntentValidation.RequireText(value.Title, 160);
            if (value.Rule is null)
            {
                throw new IntentValidationException("Provide a rule configuration.");
            }

            IntentValidation.Validate(value.Rule);
        }

        var prior = previousId is Guid id ? await database.ProtectionRules.AsNoTracking()
            .SingleOrDefaultAsync(item => item.WorkspaceId == workspace && item.Id == id, token) : null;
        repo = previousId is null ? repo : prior?.RepositoryId ?? Guid.Empty;
        if (!await HasAccessAsync(user, workspace, repo, true, token))
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(repo), token);
        if (!await HasAccessAsync(user, workspace, repo, true, token))
        {
            return null;
        }

        var latest = IntentRunQueue.CurrentRules(database, workspace, repo);
        if (prior is not null && (prior.IsDeleted || !await latest.AnyAsync(item => item.Id == prior.Id, token)))
        {
            throw new IntentConflictException("This protection rule revision is no longer current.");
        }

        if (prior is null && await latest.CountAsync(item => !item.IsDeleted, token) >= 100)
        {
            throw new IntentValidationException("A repository can have up to 100 active rules.");
        }

        var version = await database.ProtectionRules.Where(item => item.WorkspaceId == workspace && item.RepositoryId == repo)
            .MaxAsync(item => (int?)item.PolicyRevision, token) ?? 0;
        var row = new ProtectionRule
        {
            WorkspaceId = workspace, RepositoryId = repo, PolicyRevision = version + 1,
            RuleKey = prior?.RuleKey ?? $"rule:{Guid.NewGuid():N}",
            Type = value?.Rule.Type ?? prior!.Type, Title = value?.Title ?? prior!.Title,
            ConfigurationJson = value is null ? prior!.ConfigurationJson : JsonSerializer.Serialize(value.Rule, Json),
            IsDeleted = value is null
        };
        database.ProtectionRules.Add(row);
        Audit(user, workspace, repo, row.Id, row.IsDeleted ? "rule.deleted" : "rule.saved",
            new { row.RuleKey, row.PolicyRevision });
        await database.SaveChangesAsync(token);
        var activePulls = await database.PullRequests.Where(item => item.WorkspaceId == workspace && item.RepositoryId == repo &&
            item.ClosedAtUtc == null && database.AnalysisRuns.Any(run => run.PullRequestId == item.Id &&
                run.SupersededAtUtc == null)).ToListAsync(token);
        foreach (var pull in activePulls)
        {
            await QueuePolicyChangeAsync(pull, token);
        }

        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return ToRule(row);
    }

    public async Task<IReadOnlyList<OverrideView>?> ListOverridesAsync(Guid user, Guid workspace, Guid pullId,
        CancellationToken token)
    {
        var pull = await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == pullId, token);
        return pull is null || !await HasAccessAsync(user, workspace, pull.RepositoryId, false, token) ? null :
            (await database.IntentRuleOverrides.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
                item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id)
                .OrderByDescending(item => item.CreatedAtUtc).Take(100).ToListAsync(token)).Select(ToOverride).ToArray();
    }

    public async Task<OverrideView?> WriteOverrideAsync(Guid user, Guid workspace, Guid pullId, Guid? revokeId,
        WriteOverride? value, CancellationToken token)
    {
        var initial = await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == pullId, token);
        if (initial is null || !await HasAccessAsync(user, workspace, initial.RepositoryId, true, token))
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(initial.RepositoryId), token);
        if (!await HasAccessAsync(user, workspace, initial.RepositoryId, true, token))
        {
            return null;
        }

        var pull = await FindPullAsync(workspace, initial.RepositoryId, pullId, token);
        if (pull is null)
        {
            return null;
        }

        IntentRuleOverride row;
        if (revokeId is Guid id)
        {
            var existing = await database.IntentRuleOverrides.SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
                item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.Id == id, token);
            if (existing is null)
            {
                return null;
            }

            if (existing.RevokedAtUtc is not null)
            {
                return ToOverride(existing);
            }

            row = existing;
            row.RevokedAtUtc = time.GetUtcNow();
        }
        else
        {
            if (value is null || !IntentValidation.Sha(value.HeadSha, 40) ||
                value.Path is not null && !IntentValidation.CanonicalPath(value.Path))
            {
                throw new IntentValidationException("Specify the exact head SHA and, optionally, an exact repository path.");
            }

            IntentValidation.RequireText(value.RuleId, 100);
            IntentValidation.RequireText(value.Reason, 1000);
            if (!string.Equals(value.HeadSha, pull.HeadSha, StringComparison.OrdinalIgnoreCase))
            {
                throw new IntentConflictException("The pull request head has changed.");
            }

            var inputs = await queue.InputsAsync(pull, token);
            var exists = IntentEvaluator.EffectiveRules(inputs).Any(rule => rule.Id == value.RuleId) ||
                value.RuleId == "intent:scope" && inputs.Intent is not null ||
                value.RuleId == "policy:scope" && inputs.Rules.Any(rule => rule.Spec.Type == ProtectionRuleType.AllowedPath);
            if (!exists)
            {
                throw new IntentValidationException("The rule is not applicable to the current intent or policy.");
            }

            if (inputs.Overrides.Length >= 100)
            {
                throw new IntentValidationException("This run already has 100 active exceptions.");
            }

            row = new IntentRuleOverride
            {
                WorkspaceId = workspace, RepositoryId = pull.RepositoryId, PullRequestId = pull.Id,
                HeadSha = pull.HeadSha, RuleId = value.RuleId, Reason = value.Reason, Path = value.Path,
                DevelopmentIntentId = inputs.IntentVersionId, PolicyRevision = inputs.PolicyVersion, CreatedBy = user
            };
            database.IntentRuleOverrides.Add(row);
        }

        Audit(user, workspace, pull.RepositoryId, row.Id, revokeId is null ? "override.created" : "override.revoked",
            new { row.RuleId, row.PullRequestId, row.HeadSha, row.Reason, row.Path });
        await database.SaveChangesAsync(token);
        await QueuePolicyChangeAsync(pull, token);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return ToOverride(row);
    }

    private async Task RequireLatestAsync(DevelopmentIntent intent, CancellationToken token)
    {
        if (await database.DevelopmentIntents.AnyAsync(item => item.WorkspaceId == intent.WorkspaceId &&
            item.RepositoryId == intent.RepositoryId && item.IntentKey == intent.IntentKey && item.Revision > intent.Revision, token))
        {
            throw new IntentConflictException("A newer intent revision already exists.");
        }
    }

    private async Task RequireAuthorOrReviewerAsync(Guid user, DevelopmentIntent row, CancellationToken token)
    {
        if (row.AuthorUserId != user && !await HasAccessAsync(user, row.WorkspaceId, row.RepositoryId, true, token))
        {
            throw new GitHubAuthorizationException();
        }
    }

    private async Task ValidatePullAsync(Guid workspace, Guid repo, Guid? pullId, CancellationToken token)
    {
        if (pullId is Guid pull && await FindPullAsync(workspace, repo, pull, token) is null)
        {
            throw new IntentValidationException("The pull request is not connected to this repository.");
        }
    }

    private Task<PullRequest?> FindPullAsync(Guid workspace, Guid repo, Guid pull, CancellationToken token) =>
        database.PullRequests.SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repo && item.Id == pull, token);

    private Task<DevelopmentIntent?> FindIntentAsync(Guid workspace, Guid id, CancellationToken token) =>
        database.DevelopmentIntents.SingleOrDefaultAsync(item => item.WorkspaceId == workspace && item.Id == id, token);

    private void Audit(Guid actor, Guid workspace, Guid repo, Guid target, string action, object metadata) =>
        database.AuditLogs.Add(new AuditLog
        {
            WorkspaceId = workspace, RepositoryId = repo, ActorUserId = actor, TargetId = target, Action = action,
            TargetType = "IntentLock", MetadataJson = JsonSerializer.Serialize(metadata, Json)
        });

    private static DevelopmentIntent NewVersion(Guid workspace, Guid repo, Guid author, DevelopmentIntent? previous,
        WriteIntent value, Guid? pull) => new()
    {
        WorkspaceId = workspace, RepositoryId = repo, IntentKey = previous?.IntentKey ?? Guid.NewGuid(),
        PullRequestId = pull, IssueNumber = value.IssueNumber, Revision = (previous?.Revision ?? 0) + 1,
        Title = value.Title, Rationale = value.Description, TargetBranch = value.TargetBranch, AuthorUserId = author,
        Status = IntentStatus.Draft, DefinitionJson = JsonSerializer.Serialize(value.Definition, Json)
    };

    internal static IntentView ToIntent(DevelopmentIntent row) => new(row.Id, row.IntentKey, row.RepositoryId,
        row.PullRequestId, row.IssueNumber, row.Title ?? "Legacy intent", row.Rationale, row.TargetBranch ?? "",
        row.Revision, row.Status, row.AuthorUserId, row.ApprovedByUserId, row.ApprovedAtUtc,
        row.DefinitionJson is null ? null : JsonSerializer.Deserialize<IntentDefinition>(row.DefinitionJson, Json));

    private static RuleView ToRule(ProtectionRule row) => new(row.Id, row.RuleKey, row.PolicyRevision,
        row.Title ?? "Legacy rule", JsonSerializer.Deserialize<IntentRuleSpec>(row.ConfigurationJson, Json) ??
            new IntentRuleSpec(row.Type));

    private static OverrideView ToOverride(IntentRuleOverride row) => new(row.Id, row.RuleId, row.HeadSha,
        row.Reason, row.Path, row.CreatedBy, row.CreatedAtUtc, row.RevokedAtUtc);
}
