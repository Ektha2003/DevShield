using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "personal_owner_id",
                table: "workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "webhook_deliveries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "event_metadata_json",
                table: "webhook_deliveries",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "failure_code",
                table: "webhook_deliveries",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "next_attempt_at_utc",
                table: "webhook_deliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "github_challenges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    state_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    browser_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    purpose = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    installation_number = table.Column<long>(type: "bigint", nullable: true),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_github_challenges", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_run_observations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_run_id = table.Column<long>(type: "bigint", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    workflow_id = table.Column<long>(type: "bigint", nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    conclusion = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    provider_updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_run_observations", x => x.id);
                    table.ForeignKey(
                        name: "FK_workflow_run_observations_repositories_workspace_id_reposit~",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_workspaces_personal_owner_id",
                table: "workspaces",
                column: "personal_owner_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_processed_at_utc_next_attempt_at_utc_cre~",
                table: "webhook_deliveries",
                columns: new[] { "processed_at_utc", "next_attempt_at_utc", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_github_challenges_expires_at_utc",
                table: "github_challenges",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_github_challenges_state_hash",
                table: "github_challenges",
                column: "state_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_run_observations_repository_id_provider_run_id_att~",
                table: "workflow_run_observations",
                columns: new[] { "repository_id", "provider_run_id", "attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_run_observations_workspace_id_repository_id",
                table: "workflow_run_observations",
                columns: new[] { "workspace_id", "repository_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_workspaces_users_personal_owner_id",
                table: "workspaces",
                column: "personal_owner_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_workspaces_users_personal_owner_id",
                table: "workspaces");

            migrationBuilder.DropTable(
                name: "github_challenges");

            migrationBuilder.DropTable(
                name: "workflow_run_observations");

            migrationBuilder.DropIndex(
                name: "IX_workspaces_personal_owner_id",
                table: "workspaces");

            migrationBuilder.DropIndex(
                name: "IX_webhook_deliveries_processed_at_utc_next_attempt_at_utc_cre~",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "personal_owner_id",
                table: "workspaces");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "event_metadata_json",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "failure_code",
                table: "webhook_deliveries");

            migrationBuilder.DropColumn(
                name: "next_attempt_at_utc",
                table: "webhook_deliveries");
        }
    }
}
