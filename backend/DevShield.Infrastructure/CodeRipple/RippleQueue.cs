using System.Text.Json;
using DevShield.Analysis;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using DevShield.Infrastructure.IntentLock;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.CodeRipple;

public sealed class RippleQueue(ApplicationDbContext database, IRepositoryCatalogService catalog,
    ConsumerMappingService mappings, TimeProvider time)
{
    public const string Version = "coderipple-v1";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RippleRunView?> QueueAsync(Guid user, Guid workspace, Guid pullId, RippleRequest request,
        CancellationToken token)
    {
        var paths = request.ContractPaths ?? [];
        if (request.Depth is < 0 or > 8 || paths.Length > 12 || paths.Any(path =>
            !IntentValidation.CanonicalPath(path) || Path.GetExtension(path).ToLowerInvariant() is not (".json" or ".yaml" or ".yml") ||
            path.Split('/').Any(part => part.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase))))
        {
            throw new IntentValidationException("Use depth 0–8 and at most 12 nonsensitive JSON or YAML contract paths.");
        }

        var target = await database.PullRequests.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.Id == pullId, token);
        if (target is null || await catalog.FindAsync(user, workspace, target.RepositoryId, token) is null)
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, IntentRunQueue.Key(target.RepositoryId), token);
        if (await catalog.FindAsync(user, workspace, target.RepositoryId, token) is null)
        {
            return null;
        }

        var pull = await database.PullRequests.SingleAsync(item => item.WorkspaceId == workspace && item.Id == pullId, token);
        if (pull.ClosedAtUtc is not null)
        {
            throw new IntentConflictException("The pull request is closed or unavailable.");
        }

        var visible = await mappings.ListAsync(user, workspace, target.RepositoryId, token) ?? [];
        var selected = new List<RippleMapping>();
        foreach (var group in visible.GroupBy(mapping => mapping.ConsumerRepositoryId))
        {
            var scan = await database.RepositoryScans.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
                item.RepositoryId == group.Key && (item.Status == ScanStatus.Completed || item.Status == ScanStatus.Partial))
                .OrderByDescending(item => item.CreatedAtUtc).ThenByDescending(item => item.Id)
                .Select(item => new { item.Id, item.CommitSha }).FirstOrDefaultAsync(token);
            selected.AddRange(group.Select(mapping => new RippleMapping(mapping, scan?.Id, scan?.CommitSha)));
        }

        var inputs = new RippleInputs(request.Depth, paths.Distinct().Order(StringComparer.Ordinal).ToArray(),
            user, pull.BaseBranch, selected.OrderBy(item => item.Mapping.Id).ToArray());
        var inputJson = JsonSerializer.Serialize(inputs, Json);
        var fingerprint = AnalysisInputFingerprint.Compute([Version, pull.BaseSha, pull.HeadSha, inputJson]);
        var pending = await database.AnalysisRuns.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.AnalyzerVersion == Version &&
            item.BaseSha == pull.BaseSha && item.HeadSha == pull.HeadSha && item.SupersededAtUtc == null &&
            (item.Status == AnalysisStatus.Queued || item.Status == AnalysisStatus.Running))
            .OrderByDescending(item => item.CreatedAtUtc).Take(100).ToListAsync(token);
        var inputElement = JsonSerializer.Deserialize<JsonElement>(inputJson);
        var same = pending.FirstOrDefault(item => item.ImpactInputsJson is { } pinned &&
            JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(pinned), inputElement));
        if (same is not null)
        {
            return View(same);
        }

        var existing = await database.AnalysisRuns.SingleOrDefaultAsync(item => item.WorkspaceId == workspace &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id && item.InputFingerprint == fingerprint, token);
        if (existing is not null && existing.Status is AnalysisStatus.Queued or AnalysisStatus.Running &&
            existing.SupersededAtUtc is null)
        {
            return View(existing);
        }

        var run = new AnalysisRun
        {
            WorkspaceId = workspace, RepositoryId = pull.RepositoryId, PullRequestId = pull.Id,
            BaseSha = pull.BaseSha, HeadSha = pull.HeadSha, AnalyzerVersion = Version,
            InputFingerprint = existing is null ? fingerprint : AnalysisInputFingerprint.Compute([fingerprint, Guid.NewGuid().ToString()]),
            ImpactInputsJson = inputJson, Status = AnalysisStatus.Queued
        };

        var obsolete = await database.AnalysisRuns.Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == pull.RepositoryId && item.PullRequestId == pull.Id &&
            item.AnalyzerVersion == Version && item.SupersededAtUtc == null &&
            (item.HeadSha != pull.HeadSha || item.BaseSha != pull.BaseSha)).ToListAsync(token);
        foreach (var previous in obsolete)
        {
            previous.SupersededAtUtc = time.GetUtcNow();
        }

        database.AnalysisRuns.Add(run);
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return View(run);
    }

    internal static RippleRunView View(AnalysisRun run) => new(run.Id, run.RepositoryId, run.PullRequestId,
        run.Status, run.BaseSha, run.HeadSha, run.MergeBaseSha, run.SupersededAtUtc);
}
