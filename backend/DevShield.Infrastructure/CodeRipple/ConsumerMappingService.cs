using System.Text.Json;
using DevShield.Application;
using DevShield.Application.CodeRipple;
using DevShield.Application.IntentLock;
using DevShield.Domain;
using DevShield.Infrastructure.GitHub;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure.CodeRipple;

public sealed class ConsumerMappingService(ApplicationDbContext database, IRepositoryCatalogService catalog, TimeProvider time)
{
    public async Task<ConsumerMappingView?> CreateAsync(Guid user, Guid workspace, Guid provider,
        WriteConsumerMapping request, CancellationToken token)
    {
        var method = EndpointIdentity.Method(request.Method);
        var route = EndpointIdentity.Route(request.Route);
        if (provider == request.ConsumerRepositoryId || request.ConsumerRepositoryId == Guid.Empty ||
            method is null || route is null || request.ConsumerPath is { } path &&
            (!IntentValidation.CanonicalPath(path) || System.Text.Encoding.UTF8.GetByteCount(path) > 500))
        {
            throw new IntentValidationException("Specify a different connected consumer, a supported operation and an optional canonical file path.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, $"consumer-mappings:{provider}", token);
        if (!await CanAccessAsync(user, workspace, provider, request.ConsumerRepositoryId, token))
        {
            return null;
        }

        var consumerPath = request.ConsumerPath ?? "";
        var rows = database.ConsumerMappings.Where(item => item.WorkspaceId == workspace && item.RepositoryId == provider &&
            item.RemovedAtUtc == null);
        var existing = await rows.SingleOrDefaultAsync(item => item.ConsumerRepositoryId == request.ConsumerRepositoryId &&
            item.Method == method && item.Route == route && item.ConsumerPath == consumerPath, token);
        if (existing is not null)
        {
            return View(existing);
        }

        if (await rows.CountAsync(token) >= 100)
        {
            throw new IntentValidationException("A provider can have at most 100 active mappings.");
        }

        var mapping = new ConsumerMapping
        {
            WorkspaceId = workspace, RepositoryId = provider, ConsumerRepositoryId = request.ConsumerRepositoryId,
            Method = method, Route = route, ConsumerPath = consumerPath, CreatedBy = user
        };
        database.ConsumerMappings.Add(mapping);
        Record(user, mapping, "consumer-mapping.created");
        await database.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return View(mapping);
    }

    public async Task<IReadOnlyList<ConsumerMappingView>?> ListAsync(Guid user, Guid workspace, Guid provider,
        CancellationToken token)
    {
        if (await catalog.FindAsync(user, workspace, provider, token) is null)
        {
            return null;
        }

        var rows = await database.ConsumerMappings.AsNoTracking().Where(item => item.WorkspaceId == workspace &&
            item.RepositoryId == provider && item.RemovedAtUtc == null).OrderBy(item => item.Id).Take(100).ToListAsync(token);
        var visible = new HashSet<Guid>();
        foreach (var repo in rows.Select(item => item.ConsumerRepositoryId).Distinct())
        {
            if (await catalog.FindAsync(user, workspace, repo, token) is not null)
            {
                visible.Add(repo);
            }
        }

        return rows.Where(item => visible.Contains(item.ConsumerRepositoryId)).Select(View).ToArray();
    }

    public async Task<bool> RemoveAsync(Guid user, Guid workspace, Guid id, CancellationToken token)
    {
        var candidate = await database.ConsumerMappings.AsNoTracking().SingleOrDefaultAsync(
            item => item.WorkspaceId == workspace && item.Id == id, token);
        if (candidate is null)
        {
            return false;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(token);
        await IntegrationLocks.LockAsync(database, $"consumer-mappings:{candidate.RepositoryId}", token);
        if (!await CanAccessAsync(user, workspace, candidate.RepositoryId, candidate.ConsumerRepositoryId, token) ||
            candidate.CreatedBy != user && !await database.WorkspaceMembers.AnyAsync(item => item.WorkspaceId == workspace &&
                item.UserId == user && (item.Role == WorkspaceRole.Owner || item.Role == WorkspaceRole.Reviewer), token))
        {
            return false;
        }

        var mapping = await database.ConsumerMappings.SingleAsync(item => item.WorkspaceId == workspace && item.Id == id, token);
        if (mapping.RemovedAtUtc is null)
        {
            mapping.RemovedAtUtc = time.GetUtcNow();
            Record(user, mapping, "consumer-mapping.removed");
            await database.SaveChangesAsync(token);
        }

        await transaction.CommitAsync(token);
        return true;
    }

    private async Task<bool> CanAccessAsync(Guid user, Guid workspace, Guid provider, Guid consumer, CancellationToken token) =>
        await catalog.FindAsync(user, workspace, provider, token) is not null &&
        await catalog.FindAsync(user, workspace, consumer, token) is not null;

    private void Record(Guid actor, ConsumerMapping mapping, string action) =>
        database.AuditLogs.Add(new AuditLog
        {
            WorkspaceId = mapping.WorkspaceId, RepositoryId = mapping.RepositoryId, ActorUserId = actor,
            Action = action, TargetType = "ConsumerMapping", TargetId = mapping.Id,
            MetadataJson = JsonSerializer.Serialize(new { mapping.ConsumerRepositoryId, mapping.Method, mapping.Route })
        });

    private static ConsumerMappingView View(ConsumerMapping item) =>
        new(item.Id, item.RepositoryId, item.ConsumerRepositoryId, item.Method, item.Route,
            item.ConsumerPath.Length == 0 ? null : item.ConsumerPath);
}
