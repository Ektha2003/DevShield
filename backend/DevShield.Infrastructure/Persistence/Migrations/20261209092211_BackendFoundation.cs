using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BackendFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "tenants", newName: "workspaces");
            migrationBuilder.RenameColumn(name: "created_at", table: "workspaces", newName: "created_at_utc");
            migrationBuilder.Sql("ALTER TABLE workspaces RENAME CONSTRAINT \"PK_tenants\" TO \"PK_workspaces\";");
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at_utc", table: "workspaces", type: "timestamp with time zone", nullable: true);
            migrationBuilder.Sql("UPDATE workspaces SET updated_at_utc = created_at_utc;");
            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "updated_at_utc", table: "workspaces", type: "timestamp with time zone",
                nullable: false, oldClrType: typeof(DateTimeOffset), oldNullable: true);

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_user_id = table.Column<long>(type: "bigint", nullable: false),
                    login = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.CheckConstraint("ck_users_provider_id", "github_user_id > 0");
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refresh_tokens", x => x.id);
                    table.ForeignKey(
                        name: "FK_refresh_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "github_installations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_installation_id = table.Column<long>(type: "bigint", nullable: false),
                    github_account_id = table.Column<long>(type: "bigint", nullable: false),
                    account_login = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    suspended_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_github_installations", x => x.id);
                    table.UniqueConstraint("AK_github_installations_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_github_installations_provider_ids", "github_installation_id > 0 AND github_account_id > 0");
                    table.ForeignKey(
                        name: "FK_github_installations_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workspace_members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workspace_members", x => x.id);
                    table.UniqueConstraint("AK_workspace_members_workspace_id_user_id", x => new { x.workspace_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_workspace_members_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_workspace_members_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repositories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_repository_id = table.Column<long>(type: "bigint", nullable: false),
                    full_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    default_branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repositories", x => x.id);
                    table.UniqueConstraint("AK_repositories_workspace_id_id", x => new { x.workspace_id, x.id });
                    table.CheckConstraint("ck_repositories_provider_id", "github_repository_id > 0");
                    table.ForeignKey(
                        name: "FK_repositories_github_installations_workspace_id_github_insta~",
                        columns: x => new { x.workspace_id, x.github_installation_id },
                        principalTable: "github_installations",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_repositories_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    read_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_notifications_workspace_members_workspace_id_user_id",
                        columns: x => new { x.workspace_id, x.user_id },
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notifications_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    target_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => x.id);
                    table.ForeignKey(
                        name: "FK_audit_logs_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_audit_logs_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_audit_logs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "branches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_branches", x => x.id);
                    table.ForeignKey(
                        name: "FK_branches_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_branches_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "protection_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    rule_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    configuration_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_protection_rules", x => x.id);
                    table.ForeignKey(
                        name: "FK_protection_rules_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_protection_rules_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pull_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    base_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    closed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pull_requests", x => x.id);
                    table.UniqueConstraint("AK_pull_requests_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.CheckConstraint("ck_pull_requests_number", "number > 0");
                    table.ForeignKey(
                        name: "FK_pull_requests_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pull_requests_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repository_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repository_grants", x => x.id);
                    table.ForeignKey(
                        name: "FK_repository_grants_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_repository_grants_workspace_members_workspace_id_user_id",
                        columns: x => new { x.workspace_id, x.user_id },
                        principalTable: "workspace_members",
                        principalColumns: new[] { "workspace_id", "user_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_repository_grants_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repository_scans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    analyzer_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    coverage_json = table.Column<string>(type: "jsonb", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repository_scans", x => x.id);
                    table.UniqueConstraint("AK_repository_scans_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.ForeignKey(
                        name: "FK_repository_scans_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_repository_scans_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: true),
                    delivery_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    processed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_github_installations_workspace_id_github~",
                        columns: x => new { x.workspace_id, x.github_installation_id },
                        principalTable: "github_installations",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "development_intents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pull_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    author_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rationale = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_development_intents", x => x.id);
                    table.UniqueConstraint("AK_development_intents_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.CheckConstraint("ck_development_intents_revision", "revision > 0");
                    table.ForeignKey(
                        name: "FK_development_intents_pull_requests_workspace_id_repository_i~",
                        columns: x => new { x.workspace_id, x.repository_id, x.pull_request_id },
                        principalTable: "pull_requests",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_development_intents_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_development_intents_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_development_intents_users_author_user_id",
                        column: x => x.author_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_development_intents_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pull_request_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pull_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    previous_path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    change_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pull_request_files", x => x.id);
                    table.ForeignKey(
                        name: "FK_pull_request_files_pull_requests_workspace_id_repository_id~",
                        columns: x => new { x.workspace_id, x.repository_id, x.pull_request_id },
                        principalTable: "pull_requests",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pull_request_files_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pull_request_files_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "api_contracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    content_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_api_contracts", x => x.id);
                    table.ForeignKey(
                        name: "FK_api_contracts_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_api_contracts_repository_scans_workspace_id_repository_id_r~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_api_contracts_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "behaviour_snapshots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    evidence_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_behaviour_snapshots", x => x.id);
                    table.ForeignKey(
                        name: "FK_behaviour_snapshots_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_behaviour_snapshots_repository_scans_workspace_id_repositor~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_behaviour_snapshots_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "code_symbols",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    symbol_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    kind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    start_line = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_code_symbols", x => x.id);
                    table.UniqueConstraint("AK_code_symbols_workspace_id_repository_id_repository_scan_id_~", x => new { x.workspace_id, x.repository_id, x.repository_scan_id, x.id });
                    table.ForeignKey(
                        name: "FK_code_symbols_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_code_symbols_repository_scans_workspace_id_repository_id_re~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_code_symbols_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "analysis_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pull_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    development_intent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    base_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    analyzer_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    input_fingerprint = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    superseded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_runs", x => x.id);
                    table.UniqueConstraint("AK_analysis_runs_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.ForeignKey(
                        name: "FK_analysis_runs_development_intents_workspace_id_repository_i~",
                        columns: x => new { x.workspace_id, x.repository_id, x.development_intent_id },
                        principalTable: "development_intents",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_runs_pull_requests_workspace_id_repository_id_pull~",
                        columns: x => new { x.workspace_id, x.repository_id, x.pull_request_id },
                        principalTable: "pull_requests",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_runs_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "intent_scopes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    development_intent_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path_pattern = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_intent_scopes", x => x.id);
                    table.ForeignKey(
                        name: "FK_intent_scopes_development_intents_workspace_id_repository_i~",
                        columns: x => new { x.workspace_id, x.repository_id, x.development_intent_id },
                        principalTable: "development_intents",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_intent_scopes_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_intent_scopes_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dependency_nodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code_symbol_id = table.Column<Guid>(type: "uuid", nullable: true),
                    node_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    kind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependency_nodes", x => x.id);
                    table.UniqueConstraint("AK_dependency_nodes_workspace_id_repository_id_repository_scan~", x => new { x.workspace_id, x.repository_id, x.repository_scan_id, x.id });
                    table.ForeignKey(
                        name: "FK_dependency_nodes_code_symbols_workspace_id_repository_id_re~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id, x.code_symbol_id },
                        principalTable: "code_symbols",
                        principalColumns: new[] { "workspace_id", "repository_id", "repository_scan_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_nodes_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_nodes_repository_scans_workspace_id_repository_i~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_nodes_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "analysis_findings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    analysis_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    engine = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    rule_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    severity = table.Column<int>(type: "integer", nullable: false),
                    confidence = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<int>(type: "integer", nullable: false),
                    path = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    line = table.Column<int>(type: "integer", nullable: true),
                    evidence_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_findings", x => x.id);
                    table.ForeignKey(
                        name: "FK_analysis_findings_analysis_runs_workspace_id_repository_id_~",
                        columns: x => new { x.workspace_id, x.repository_id, x.analysis_run_id },
                        principalTable: "analysis_runs",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_findings_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_analysis_findings_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "github_check_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    analysis_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_check_run_id = table.Column<long>(type: "bigint", nullable: true),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engine = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    conclusion = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_github_check_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_github_check_runs_analysis_runs_workspace_id_repository_id_~",
                        columns: x => new { x.workspace_id, x.repository_id, x.analysis_run_id },
                        principalTable: "analysis_runs",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_github_check_runs_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_github_check_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "regression_test_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    analysis_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_workflow_id = table.Column<long>(type: "bigint", nullable: false),
                    github_run_id = table.Column<long>(type: "bigint", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    tested_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    conclusion = table.Column<int>(type: "integer", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_regression_test_runs", x => x.id);
                    table.UniqueConstraint("AK_regression_test_runs_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.CheckConstraint("ck_regression_test_runs_attempt", "attempt > 0");
                    table.ForeignKey(
                        name: "FK_regression_test_runs_analysis_runs_workspace_id_repository_~",
                        columns: x => new { x.workspace_id, x.repository_id, x.analysis_run_id },
                        principalTable: "analysis_runs",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_regression_test_runs_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_regression_test_runs_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dependency_edges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependency_edges", x => x.id);
                    table.ForeignKey(
                        name: "FK_dependency_edges_dependency_nodes_workspace_id_repository_i~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id, x.source_node_id },
                        principalTable: "dependency_nodes",
                        principalColumns: new[] { "workspace_id", "repository_id", "repository_scan_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_edges_dependency_nodes_workspace_id_repository_~1",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id, x.target_node_id },
                        principalTable: "dependency_nodes",
                        principalColumns: new[] { "workspace_id", "repository_id", "repository_scan_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_edges_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_edges_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "regression_test_results",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    regression_test_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    github_job_id = table.Column<long>(type: "bigint", nullable: false),
                    job_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    conclusion = table.Column<int>(type: "integer", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_regression_test_results", x => x.id);
                    table.ForeignKey(
                        name: "FK_regression_test_results_regression_test_runs_workspace_id_r~",
                        columns: x => new { x.workspace_id, x.repository_id, x.regression_test_run_id },
                        principalTable: "regression_test_runs",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_regression_test_results_repositories_workspace_id_repositor~",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_regression_test_results_workspaces_workspace_id",
                        column: x => x.workspace_id,
                        principalTable: "workspaces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_findings_analysis_run_id_category_severity",
                table: "analysis_findings",
                columns: new[] { "analysis_run_id", "category", "severity" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_findings_workspace_id_repository_id_analysis_run_id",
                table: "analysis_findings",
                columns: new[] { "workspace_id", "repository_id", "analysis_run_id" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_pull_request_id_input_fingerprint",
                table: "analysis_runs",
                columns: new[] { "pull_request_id", "input_fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_status_created_at_utc",
                table: "analysis_runs",
                columns: new[] { "status", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_workspace_id_repository_id_created_at_utc",
                table: "analysis_runs",
                columns: new[] { "workspace_id", "repository_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_workspace_id_repository_id_development_intent~",
                table: "analysis_runs",
                columns: new[] { "workspace_id", "repository_id", "development_intent_id" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_workspace_id_repository_id_pull_request_id",
                table: "analysis_runs",
                columns: new[] { "workspace_id", "repository_id", "pull_request_id" });

            migrationBuilder.CreateIndex(
                name: "IX_api_contracts_repository_scan_id_path",
                table: "api_contracts",
                columns: new[] { "repository_scan_id", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_api_contracts_workspace_id_repository_id_repository_scan_id",
                table: "api_contracts",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_actor_user_id",
                table: "audit_logs",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_workspace_id_created_at_utc",
                table: "audit_logs",
                columns: new[] { "workspace_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_workspace_id_repository_id",
                table: "audit_logs",
                columns: new[] { "workspace_id", "repository_id" });

            migrationBuilder.CreateIndex(
                name: "IX_behaviour_snapshots_repository_scan_id_rule_key",
                table: "behaviour_snapshots",
                columns: new[] { "repository_scan_id", "rule_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_behaviour_snapshots_workspace_id_repository_id_repository_s~",
                table: "behaviour_snapshots",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id" });

            migrationBuilder.CreateIndex(
                name: "IX_branches_workspace_id_repository_id_name",
                table: "branches",
                columns: new[] { "workspace_id", "repository_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_code_symbols_repository_scan_id_symbol_key",
                table: "code_symbols",
                columns: new[] { "repository_scan_id", "symbol_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dependency_edges_repository_scan_id_source_node_id_target_n~",
                table: "dependency_edges",
                columns: new[] { "repository_scan_id", "source_node_id", "target_node_id", "kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dependency_edges_repository_scan_id_target_node_id",
                table: "dependency_edges",
                columns: new[] { "repository_scan_id", "target_node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_edges_workspace_id_repository_id_repository_sca~1",
                table: "dependency_edges",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id", "target_node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_edges_workspace_id_repository_id_repository_scan~",
                table: "dependency_edges",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id", "source_node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_nodes_repository_scan_id_node_key",
                table: "dependency_nodes",
                columns: new[] { "repository_scan_id", "node_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dependency_nodes_workspace_id_repository_id_repository_scan~",
                table: "dependency_nodes",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id", "code_symbol_id" });

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_approved_by_user_id",
                table: "development_intents",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_author_user_id",
                table: "development_intents",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_pull_request_id_revision",
                table: "development_intents",
                columns: new[] { "pull_request_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_workspace_id_repository_id_pull_request~",
                table: "development_intents",
                columns: new[] { "workspace_id", "repository_id", "pull_request_id" });

            migrationBuilder.CreateIndex(
                name: "IX_github_check_runs_repository_id_github_check_run_id",
                table: "github_check_runs",
                columns: new[] { "repository_id", "github_check_run_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_github_check_runs_repository_id_head_sha_engine",
                table: "github_check_runs",
                columns: new[] { "repository_id", "head_sha", "engine" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_github_check_runs_workspace_id_repository_id_analysis_run_id",
                table: "github_check_runs",
                columns: new[] { "workspace_id", "repository_id", "analysis_run_id" });

            migrationBuilder.CreateIndex(
                name: "IX_github_installations_github_installation_id",
                table: "github_installations",
                column: "github_installation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_intent_scopes_development_intent_id_path_pattern",
                table: "intent_scopes",
                columns: new[] { "development_intent_id", "path_pattern" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_intent_scopes_workspace_id_repository_id_development_intent~",
                table: "intent_scopes",
                columns: new[] { "workspace_id", "repository_id", "development_intent_id" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_workspace_id_user_id_read_at_utc_created_at_u~",
                table: "notifications",
                columns: new[] { "workspace_id", "user_id", "read_at_utc", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_protection_rules_workspace_id_repository_id_policy_revision~",
                table: "protection_rules",
                columns: new[] { "workspace_id", "repository_id", "policy_revision", "rule_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pull_request_files_pull_request_id_head_sha_path",
                table: "pull_request_files",
                columns: new[] { "pull_request_id", "head_sha", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pull_request_files_workspace_id_repository_id_pull_request_~",
                table: "pull_request_files",
                columns: new[] { "workspace_id", "repository_id", "pull_request_id" });

            migrationBuilder.CreateIndex(
                name: "IX_pull_requests_workspace_id_repository_id_number",
                table: "pull_requests",
                columns: new[] { "workspace_id", "repository_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pull_requests_workspace_id_repository_id_updated_at_utc",
                table: "pull_requests",
                columns: new[] { "workspace_id", "repository_id", "updated_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_expires_at_utc",
                table: "refresh_tokens",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_token_hash",
                table: "refresh_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_user_id_session_id",
                table: "refresh_tokens",
                columns: new[] { "user_id", "session_id" });

            migrationBuilder.CreateIndex(
                name: "IX_regression_test_results_regression_test_run_id_github_job_id",
                table: "regression_test_results",
                columns: new[] { "regression_test_run_id", "github_job_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_regression_test_results_workspace_id_repository_id_regressi~",
                table: "regression_test_results",
                columns: new[] { "workspace_id", "repository_id", "regression_test_run_id" });

            migrationBuilder.CreateIndex(
                name: "IX_regression_test_runs_analysis_run_id_github_run_id_attempt",
                table: "regression_test_runs",
                columns: new[] { "analysis_run_id", "github_run_id", "attempt" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_regression_test_runs_workspace_id_repository_id_analysis_ru~",
                table: "regression_test_runs",
                columns: new[] { "workspace_id", "repository_id", "analysis_run_id" });

            migrationBuilder.CreateIndex(
                name: "IX_repositories_workspace_id_github_installation_id",
                table: "repositories",
                columns: new[] { "workspace_id", "github_installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_repositories_workspace_id_github_repository_id",
                table: "repositories",
                columns: new[] { "workspace_id", "github_repository_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_repository_grants_workspace_id_repository_id_user_id",
                table: "repository_grants",
                columns: new[] { "workspace_id", "repository_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_repository_grants_workspace_id_user_id",
                table: "repository_grants",
                columns: new[] { "workspace_id", "user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scans_status_created_at_utc",
                table: "repository_scans",
                columns: new[] { "status", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scans_workspace_id_repository_id_commit_sha_anal~",
                table: "repository_scans",
                columns: new[] { "workspace_id", "repository_id", "commit_sha", "analyzer_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_github_user_id",
                table: "users",
                column: "github_user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_delivery_id",
                table: "webhook_deliveries",
                column: "delivery_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_processed_at_utc_created_at_utc",
                table: "webhook_deliveries",
                columns: new[] { "processed_at_utc", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_workspace_id_github_installation_id",
                table: "webhook_deliveries",
                columns: new[] { "workspace_id", "github_installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_workspace_id_repository_id",
                table: "webhook_deliveries",
                columns: new[] { "workspace_id", "repository_id" });

            migrationBuilder.CreateIndex(
                name: "IX_workspace_members_user_id",
                table: "workspace_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_workspace_members_workspace_id_user_id",
                table: "workspace_members",
                columns: new[] { "workspace_id", "user_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "analysis_findings");

            migrationBuilder.DropTable(
                name: "api_contracts");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "behaviour_snapshots");

            migrationBuilder.DropTable(
                name: "branches");

            migrationBuilder.DropTable(
                name: "dependency_edges");

            migrationBuilder.DropTable(
                name: "github_check_runs");

            migrationBuilder.DropTable(
                name: "intent_scopes");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "protection_rules");

            migrationBuilder.DropTable(
                name: "pull_request_files");

            migrationBuilder.DropTable(
                name: "refresh_tokens");

            migrationBuilder.DropTable(
                name: "regression_test_results");

            migrationBuilder.DropTable(
                name: "repository_grants");

            migrationBuilder.DropTable(
                name: "webhook_deliveries");

            migrationBuilder.DropTable(
                name: "dependency_nodes");

            migrationBuilder.DropTable(
                name: "regression_test_runs");

            migrationBuilder.DropTable(
                name: "workspace_members");

            migrationBuilder.DropTable(
                name: "code_symbols");

            migrationBuilder.DropTable(
                name: "analysis_runs");

            migrationBuilder.DropTable(
                name: "repository_scans");

            migrationBuilder.DropTable(
                name: "development_intents");

            migrationBuilder.DropTable(
                name: "pull_requests");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "repositories");

            migrationBuilder.DropTable(
                name: "github_installations");

            migrationBuilder.DropColumn(name: "updated_at_utc", table: "workspaces");
            migrationBuilder.Sql("ALTER TABLE workspaces RENAME CONSTRAINT \"PK_workspaces\" TO \"PK_tenants\";");
            migrationBuilder.RenameColumn(name: "created_at_utc", table: "workspaces", newName: "created_at");
            migrationBuilder.RenameTable(name: "workspaces", newName: "tenants");
        }
    }
}
