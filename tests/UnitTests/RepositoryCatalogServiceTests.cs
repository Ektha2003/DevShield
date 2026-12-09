using DevShield.Application;
using DevShield.Domain;

namespace DevShield.UnitTests;

public sealed class RepositoryCatalogServiceTests
{
    [Fact]
    public async Task PaginationReturnsLastVisibleItemAsCursorAndPropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var catalog = new StubCatalog();
        var service = new RepositoryCatalogService(catalog);
        var userId = Guid.NewGuid();
        var workspaceId = Guid.NewGuid();
        var cursor = Guid.NewGuid();

        var page = await service.ListAsync(userId, workspaceId, cursor, 2, cancellation.Token);

        Assert.Equal(2, page.Items.Count);
        Assert.Equal(page.Items[1].Id, page.NextCursor);
        Assert.Equal((userId, workspaceId, cursor, 3, cancellation.Token), catalog.LastRequest);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task RejectsPageSizesOutsideBounds(int pageSize)
    {
        var service = new RepositoryCatalogService(new StubCatalog());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.ListAsync(Guid.NewGuid(), Guid.NewGuid(), null, pageSize, CancellationToken.None));
    }

    private sealed class StubCatalog : IRepositoryCatalog
    {
        public Task<RepositorySummary?> FindVisibleAsync(Guid userId, Guid workspaceId, Guid repositoryId,
            CancellationToken cancellationToken) => Task.FromResult<RepositorySummary?>(null);

        public (Guid, Guid, Guid?, int, CancellationToken) LastRequest { get; private set; }

        public Task<IReadOnlyList<RepositorySummary>> ListVisibleAsync(
            Guid userId, Guid workspaceId, Guid? after, int limit, CancellationToken cancellationToken)
        {
            LastRequest = (userId, workspaceId, after, limit, cancellationToken);
            IReadOnlyList<RepositorySummary> rows = Enumerable.Range(1, limit)
                .Select(index => new RepositorySummary(Guid.NewGuid(), $"fixtures/repo-{index}", "main",
                    RepositoryStatus.Connected)).ToArray();
            return Task.FromResult(rows);
        }

        public Task<AnalysisRunSummary?> FindVisibleRunAsync(
            Guid userId, Guid workspaceId, Guid repositoryId, Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<AnalysisRunSummary?>(null);
    }
}
