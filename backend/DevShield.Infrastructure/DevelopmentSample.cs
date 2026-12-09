using DevShield.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevShield.Infrastructure;

public static class DevelopmentSample
{
    public static async Task SeedAsync(ApplicationDbContext database, CancellationToken cancellationToken)
    {
        var workspaceId = Guid.Parse("4070f8b0-e5f4-4b99-a844-f57d6eb37931");
        if (await database.Workspaces.AnyAsync(workspace => workspace.Id == workspaceId, cancellationToken))
        {
            return;
        }

        var workspace = new Workspace { Id = workspaceId, Name = "DevShield sample" };
        var owner = new User { GitHubUserId = long.MaxValue, Login = "devshield-local-sample" };
        var installation = new GitHubInstallation
        {
            WorkspaceId = workspace.Id,
            GitHubInstallationId = long.MaxValue,
            GitHubAccountId = long.MaxValue,
            AccountLogin = "devshield-local-sample"
        };
        database.AddRange(workspace, owner, installation,
            new WorkspaceMember { WorkspaceId = workspace.Id, UserId = owner.Id, Role = WorkspaceRole.Owner },
            new Repository
            {
                WorkspaceId = workspace.Id,
                GitHubInstallationId = installation.Id,
                GitHubRepositoryId = long.MaxValue,
                FullName = "devshield-local-sample/ecommerce-api",
                DefaultBranch = "main",
                Status = RepositoryStatus.Pending
            });
        await database.SaveChangesAsync(cancellationToken);
    }
}
