using DevShield.Application;
using DevShield.Domain;
using DevShield.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevShield.IntegrationTests;

public sealed class PostgreSqlFoundationTests
{
    [PostgreSqlFact]
    public async Task MigrationPreservesWorkspaceAndDatabaseEnforcesOwnershipUniquenessAndConcurrency()
    {
        var connection = await CreateIsolatedSchemaAsync();
        await using var database = CreateContext(connection);
        await database.Database.MigrateAsync("20261208115900_InitialTenants");
        var historicId = Guid.NewGuid();
        var created = DateTimeOffset.UtcNow.AddDays(-1);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO tenants (id, name, created_at) VALUES ({historicId}, {"Existing workspace"}, {created})""");
        await database.Database.MigrateAsync();

        var historic = await database.Workspaces.SingleAsync(item => item.Id == historicId);
        Assert.Equal("Existing workspace", historic.Name);
        Assert.Equal(historic.CreatedAtUtc, historic.UpdatedAtUtc);

        var fixture = await AddFixtureAsync(database);
        await AssertSqlStateAsync(PostgresErrorCodes.UniqueViolation, () =>
        {
            database.Users.Add(new User { GitHubUserId = fixture.User.GitHubUserId, Login = "duplicate" });
            return database.SaveChangesAsync();
        });
        database.ChangeTracker.Clear();

        await AssertSqlStateAsync(PostgresErrorCodes.ForeignKeyViolation, () =>
        {
            database.Repositories.Add(new Repository
            {
                WorkspaceId = fixture.OtherWorkspace.Id,
                GitHubInstallationId = fixture.Repository.GitHubInstallationId,
                GitHubRepositoryId = 99,
                FullName = "fixture/invalid",
                DefaultBranch = "main"
            });
            return database.SaveChangesAsync();
        });
        database.ChangeTracker.Clear();

        await using var concurrent = CreateContext(connection);
        var original = await database.Repositories.SingleAsync();
        var stale = await concurrent.Repositories.SingleAsync();
        original.Status = RepositoryStatus.Suspended;
        await database.SaveChangesAsync();
        stale.Status = RepositoryStatus.Disconnected;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => concurrent.SaveChangesAsync());
    }

    [PostgreSqlFact]
    public async Task CatalogRequiresWorkspaceMembershipRepositoryGrantAndLiveInstallation()
    {
        var connection = await CreateIsolatedSchemaAsync();
        await using var database = CreateContext(connection);
        await database.Database.MigrateAsync();
        var fixture = await AddFixtureAsync(database);

        var services = new ServiceCollection().AddDevShieldPersistence(connection);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IRepositoryCatalogService>();

        Assert.Empty((await catalog.ListAsync(fixture.User.Id, fixture.Workspace.Id, null, 10, default)).Items);
        Assert.Null(await catalog.FindRunAsync(
            fixture.User.Id, fixture.OtherWorkspace.Id, fixture.Repository.Id, fixture.Run.Id, default));

        database.RepositoryGrants.Add(new RepositoryGrant
        {
            WorkspaceId = fixture.Workspace.Id,
            RepositoryId = fixture.Repository.Id,
            UserId = fixture.User.Id
        });
        await database.SaveChangesAsync();

        Assert.Single((await catalog.ListAsync(fixture.User.Id, fixture.Workspace.Id, null, 10, default)).Items);
        Assert.Empty((await catalog.ListAsync(
            fixture.User.Id, fixture.Workspace.Id, fixture.Repository.Id, 10, default)).Items);
        Assert.NotNull(await catalog.FindRunAsync(
            fixture.User.Id, fixture.Workspace.Id, fixture.Repository.Id, fixture.Run.Id, default));

        var installation = await database.GitHubInstallations.SingleAsync();
        installation.SuspendedAtUtc = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync();
        Assert.Null(await catalog.FindRunAsync(
            fixture.User.Id, fixture.Workspace.Id, fixture.Repository.Id, fixture.Run.Id, default));
    }

    private static async Task AssertSqlStateAsync(string state, Func<Task> operation)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(operation);
        Assert.Equal(state, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    internal static async Task<string> CreateIsolatedSchemaAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(PostgreSqlFactAttribute.ConnectionVariable)!);
        var schema = $"devshield_test_{Guid.NewGuid():N}";
        await using var database = new NpgsqlConnection(connection.ConnectionString);
        await database.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE SCHEMA {schema}", database);
        await command.ExecuteNonQueryAsync();
        connection.SearchPath = schema;
        return connection.ConnectionString;
    }

    internal static ApplicationDbContext CreateContext(string connection) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options, TimeProvider.System);

    private static async Task<Fixture> AddFixtureAsync(ApplicationDbContext database)
    {
        var workspace = new Workspace { Name = "Fixture workspace" };
        var other = new Workspace { Name = "Other workspace" };
        var user = new User { GitHubUserId = 101, Login = "fixture-developer" };
        var installation = new GitHubInstallation
        {
            WorkspaceId = workspace.Id,
            GitHubInstallationId = 201,
            GitHubAccountId = 301,
            AccountLogin = "fixture"
        };
        var repository = new Repository
        {
            WorkspaceId = workspace.Id,
            GitHubInstallationId = installation.Id,
            GitHubRepositoryId = 401,
            FullName = "fixture/one",
            DefaultBranch = "main",
            Status = RepositoryStatus.Connected
        };
        var pullRequest = new PullRequest
        {
            WorkspaceId = workspace.Id, RepositoryId = repository.Id,
            Number = 1, Title = "Fixture change", BaseSha = "base", HeadSha = "head"
        };
        var run = new AnalysisRun
        {
            WorkspaceId = workspace.Id, RepositoryId = repository.Id, PullRequestId = pullRequest.Id,
            BaseSha = "base", HeadSha = "head", InputFingerprint = "fixture", AnalyzerVersion = "fixture"
        };
        database.AddRange(workspace, other, user, installation, repository, pullRequest, run,
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = user.Id, Role = WorkspaceRole.Developer });
        await database.SaveChangesAsync();
        Assert.NotEqual(default, repository.CreatedAtUtc);
        return new Fixture(workspace, other, user, repository, run);
    }

    private sealed record Fixture(Workspace Workspace, Workspace OtherWorkspace, User User, Repository Repository,
        AnalysisRun Run);
}

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public const string ConnectionVariable = "DEVSHIELD_TEST_POSTGRES";

    public PostgreSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
        {
            Skip = $"Set {ConnectionVariable} to a disposable PostgreSQL database.";
        }
    }
}
