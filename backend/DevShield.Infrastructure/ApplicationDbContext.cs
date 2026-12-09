using System.Globalization;
using DevShield.Application;
using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure;

public sealed class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options,
    TimeProvider timeProvider) : DbContext(options), IUnitOfWork
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> WorkspaceMembers => Set<WorkspaceMember>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<GitHubInstallation> GitHubInstallations => Set<GitHubInstallation>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<ConsumerMapping> ConsumerMappings => Set<ConsumerMapping>();
    public DbSet<RepositoryGrant> RepositoryGrants => Set<RepositoryGrant>();
    public DbSet<RepositoryScan> RepositoryScans => Set<RepositoryScan>();
    public DbSet<RepositoryScanFile> RepositoryScanFiles => Set<RepositoryScanFile>();
    public DbSet<RepositoryScanEndpoint> RepositoryScanEndpoints => Set<RepositoryScanEndpoint>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<PullRequest> PullRequests => Set<PullRequest>();
    public DbSet<PullRequestFile> PullRequestFiles => Set<PullRequestFile>();
    public DbSet<DevelopmentIntent> DevelopmentIntents => Set<DevelopmentIntent>();
    public DbSet<IntentScope> IntentScopes => Set<IntentScope>();
    public DbSet<IntentRuleOverride> IntentRuleOverrides => Set<IntentRuleOverride>();
    public DbSet<ProtectionRule> ProtectionRules => Set<ProtectionRule>();
    public DbSet<CodeSymbol> CodeSymbols => Set<CodeSymbol>();
    public DbSet<DependencyNode> DependencyNodes => Set<DependencyNode>();
    public DbSet<DependencyEdge> DependencyEdges => Set<DependencyEdge>();
    public DbSet<ApiContract> ApiContracts => Set<ApiContract>();
    public DbSet<BehaviourSnapshot> BehaviourSnapshots => Set<BehaviourSnapshot>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<AnalysisFinding> AnalysisFindings => Set<AnalysisFinding>();
    public DbSet<RegressionTestRun> RegressionTestRuns => Set<RegressionTestRun>();
    public DbSet<RegressionTestResult> RegressionTestResults => Set<RegressionTestResult>();
    public DbSet<GitHubCheckRun> GitHubCheckRuns => Set<GitHubCheckRun>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(type => type.GetProperties()))
        {
            if (property.Name == "Version" && property.IsShadowProperty())
            {
                continue;
            }

            var name = property.Name.Replace("GitHub", "Github", StringComparison.Ordinal);
            property.SetColumnName(string.Concat(name.Select((character, index) =>
                index > 0 && char.IsUpper(character)
                    ? "_" + char.ToLower(character, CultureInfo.InvariantCulture)
                    : char.ToLower(character, CultureInfo.InvariantCulture).ToString())));
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampEntities();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampEntities();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampEntities()
    {
        var now = timeProvider.GetUtcNow();
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                entry.Entity.Stamp(now, entry.State == EntityState.Added);
            }
        }
    }
}
