using System.Text.Json;
using DevShield.Analysis;
using DevShield.Application;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.IntentLock;

public sealed record IntentRunView(Guid Id, Guid PullRequestId, AnalysisStatus Status, string? Verdict,
    string TargetBaseSha, string HeadSha, string? MergeBaseSha, Guid? IntentVersionId, int PolicyVersion,
    DateTimeOffset? SupersededAtUtc);

public sealed record IntentFindingView(Guid Id, Guid AnalysisRunId, string RuleId, FindingCategory Category,
    FindingSeverity Severity, FindingConfidence Confidence, string? Path, int? Line, string? BaseSha, string? HeadSha,
    string Explanation, string? Evidence, string? Remediation, string? DetectionStatus, Guid? OverrideId);

public sealed class IntentRunQueue(ApplicationDbContext database, IRepositoryCatalogService catalog, TimeProvider time)
{
    public const string Version = "intentlock-v1";
    internal static string Key(Guid repository) => $"intent-lock:{repository}";

    public async Task<IntentRunView?> EnqueueAsync(Guid user, Guid workspace, Guid pullId, CancellationToken token)
    {
        var pull = await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == pullId, token);
        if (pull is null || await catalog.FindAsync(user, workspace, pull.RepositoryId, token) is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, Key(pull.RepositoryId), token);
        if (await catalog.FindAsync(user, workspace, pull.RepositoryId, token) is null)
        {
            return null;
        }

        var current = await database.PullRequests.SingleAsync(item => item.Id == pull.Id && item.WorkspaceId == workspace, token);
        if (current.ClosedAtUtc is not null)
        {
            throw new IntentConflictException("The pull request is closed.");
        }

        var run = await EnqueueLockedAsync(current, token, manual: true);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return View(run);
    }

    internal async Task<AnalysisRun> EnqueueLockedAsync(PullRequest pull, CancellationToken token, bool manual = false)
    {
        var inputs = await InputsAsync(pull, token);
        var inputJson = JsonSerializer.Serialize(inputs, IntentPolicyService.Json);
        var evidence = await database.Set<WorkflowRunObservation>().AsNoTracking().Where(item =>
            item.WorkspaceId == pull.WorkspaceId && item.RepositoryId == pull.RepositoryId && item.HeadSha == pull.HeadSha)
            .OrderByDescending(item => item.ProviderUpdatedAtUtc).ThenBy(item => item.Id).Take(50)
            .Select(item => new { item.ProviderRunId, item.Attempt, item.Status, item.Conclusion, item.ProviderUpdatedAtUtc })
            .ToListAsync(token);
        var fingerprint = AnalysisInputFingerprint.Compute([Version, pull.BaseSha, pull.HeadSha,
            pull.BaseBranch ?? "", inputJson, JsonSerializer.Serialize(evidence)]);
        var runs = database.AnalysisRuns.Where(item => item.WorkspaceId == pull.WorkspaceId &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id);
        var active = await runs.Where(item => item.SupersededAtUtc == null).ToListAsync(token);
        var existing = await runs.SingleOrDefaultAsync(item => item.InputFingerprint == fingerprint, token);
        if (manual)
        {
            var inflight = active.FirstOrDefault(item => item.BaseSha == pull.BaseSha && item.HeadSha == pull.HeadSha &&
                item.AnalyzerVersion == Version && item.IntentInputsJson is { } original &&
                JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(original),
                    JsonSerializer.Deserialize<JsonElement>(inputJson)) &&
                item.Status is AnalysisStatus.Queued or AnalysisStatus.Running);
            if (inflight is not null)
            {
                return inflight;
            }

            if (existing is not null)
            {
                fingerprint = AnalysisInputFingerprint.Compute([fingerprint, Guid.NewGuid().ToString()]);
                existing = null;
            }
        }

        // A replay must not supersede a newer manual evaluation of the same pinned inputs.
        if (existing?.SupersededAtUtc is not null && active.Any(item => item.BaseSha == pull.BaseSha &&
            item.HeadSha == pull.HeadSha && item.AnalyzerVersion == Version && item.IntentInputsJson is { } original &&
            JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(original),
                JsonSerializer.Deserialize<JsonElement>(inputJson))))
        {
            return existing;
        }

        foreach (var old in active.Where(item => item.AnalyzerVersion is Version or "pending" && item.Id != existing?.Id))
        {
            old.SupersededAtUtc = time.GetUtcNow();
        }

        if (existing is not null)
        {
            existing.SupersededAtUtc = null;
            return existing;
        }

        var run = new AnalysisRun
        {
            WorkspaceId = pull.WorkspaceId, RepositoryId = pull.RepositoryId, PullRequestId = pull.Id,
            DevelopmentIntentId = inputs.IntentVersionId, PolicyRevision = inputs.PolicyVersion,
            BaseSha = pull.BaseSha, HeadSha = pull.HeadSha, AnalyzerVersion = Version, InputFingerprint = fingerprint,
            IntentInputsJson = inputJson, Status = AnalysisStatus.Queued
        };
        database.AnalysisRuns.Add(run);
        return run;
    }

    internal async Task<IntentInputs> InputsAsync(PullRequest pull, CancellationToken token)
    {
        var active = await database.DevelopmentIntents.AsNoTracking().Where(item => item.WorkspaceId == pull.WorkspaceId &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.Status == IntentStatus.Active &&
            item.ApprovedAtUtc != null && item.ApprovedByUserId != null && item.DefinitionJson != null)
            .OrderByDescending(item => item.ApprovedAtUtc).ThenByDescending(item => item.Id).ToListAsync(token);
        var intent = active.FirstOrDefault(item => pull.BaseBranch != null && item.TargetBranch == pull.BaseBranch);
        var definition = intent?.DefinitionJson is { } json
            ? JsonSerializer.Deserialize<IntentDefinition>(json, IntentPolicyService.Json) : null;

        var current = await CurrentRules(database, pull.WorkspaceId, pull.RepositoryId)
            .OrderBy(item => item.RuleKey).ToListAsync(token);
        var policyVersion = current.Count == 0 ? 0 : current.Max(item => item.PolicyRevision);
        var configured = current.Where(item => !item.IsDeleted && item.Title is not null).Select(item => new PolicyRule(item.RuleKey,
            JsonSerializer.Deserialize<IntentRuleSpec>(item.ConfigurationJson, IntentPolicyService.Json)!)).ToArray();
        var intentVersionId = intent?.Id;
        var exceptions = await database.IntentRuleOverrides.AsNoTracking().Where(item =>
            item.WorkspaceId == pull.WorkspaceId && item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id &&
            item.HeadSha == pull.HeadSha && item.PolicyRevision == policyVersion && item.RevokedAtUtc == null &&
            item.DevelopmentIntentId == intentVersionId)
            .OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id)
            .Select(item => new PinnedOverride(item.Id, item.RuleId, item.Path)).ToArrayAsync(token);

        return new IntentInputs(intentVersionId, policyVersion, active.Count > 0 && intent is null,
            definition, configured, exceptions);
    }

    internal async Task InvalidateLockedAsync(PullRequest pull, CancellationToken token)
    {
        var current = await database.AnalysisRuns.Where(item => item.WorkspaceId == pull.WorkspaceId &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.SupersededAtUtc == null &&
            (item.AnalyzerVersion == Version || item.AnalyzerVersion == "pending")).ToListAsync(token);
        foreach (var run in current)
        {
            run.SupersededAtUtc = time.GetUtcNow();
        }
    }

    public async Task<IntentRunView?> GetAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var run = await database.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == id && item.AnalyzerVersion == Version, token);
        return run is not null && await catalog.FindAsync(user, workspace, run.RepositoryId, token) is not null
            ? View(run) : null;
    }

    public async Task<Page<IntentFindingView>?> FindingsAsync(Guid user, Guid workspace, Guid id, Guid? after,
        int limit, CancellationToken token)
    {
        var view = await GetAsync(user, workspace, id, token);
        if (view is null)
        {
            return null;
        }

        var rows = database.AnalysisFindings.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.AnalysisRunId == id && item.Engine == "IntentLock");
        if (after is Guid cursor)
        {
            rows = rows.Where(item => item.Id.CompareTo(cursor) > 0);
        }

        var findings = await rows.OrderBy(item => item.Id).Take(limit + 1).Select(item => new IntentFindingView(
            item.Id, item.AnalysisRunId, item.RuleKey, item.Category, item.Severity, item.Confidence, item.Path,
            item.Line, item.BaseSha, item.HeadSha, item.Summary, item.EvidenceJson, item.Remediation,
            item.DetectionStatus, item.OverrideId)).ToListAsync(token);
        if (findings.Count <= limit)
        {
            return new Page<IntentFindingView>(findings, null);
        }

        findings.RemoveAt(limit);
        return new Page<IntentFindingView>(findings, findings[^1].Id);
    }

    internal static IQueryable<ProtectionRule> CurrentRules(ApplicationDbContext database, Guid workspace, Guid repository)
    {
        var rows = database.ProtectionRules.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == repository);
        return rows.Where(item => !rows.Any(next => next.RuleKey == item.RuleKey && next.PolicyRevision > item.PolicyRevision));
    }

    internal static IntentRunView View(AnalysisRun run) => new(run.Id, run.PullRequestId, run.Status, run.IntentVerdict,
        run.BaseSha, run.HeadSha, run.MergeBaseSha, run.DevelopmentIntentId, run.PolicyRevision, run.SupersededAtUtc);
}
