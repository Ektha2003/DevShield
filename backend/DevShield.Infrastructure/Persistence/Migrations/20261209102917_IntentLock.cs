using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntentLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_development_intents_pull_request_id_revision",
                table: "development_intents");

            migrationBuilder.AddColumn<string>(
                name: "base_branch",
                table: "pull_requests",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                table: "protection_rules",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "title",
                table: "protection_rules",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "pull_request_id",
                table: "development_intents",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "definition_json",
                table: "development_intents",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "intent_key",
                table: "development_intents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "issue_number",
                table: "development_intents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "target_branch",
                table: "development_intents",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "title",
                table: "development_intents",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "intent_attempts",
                table: "analysis_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "intent_evidence_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "intent_inputs_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "intent_verdict",
                table: "analysis_runs",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "lease_id",
                table: "analysis_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "lease_until_utc",
                table: "analysis_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "merge_base_sha",
                table: "analysis_runs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "base_sha",
                table: "analysis_findings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "detection_status",
                table: "analysis_findings",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "head_sha",
                table: "analysis_findings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "override_id",
                table: "analysis_findings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "remediation",
                table: "analysis_findings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "intent_rule_overrides",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    pull_request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    head_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    rule_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    development_intent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    revoked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_intent_rule_overrides", x => x.id);
                    table.UniqueConstraint("AK_intent_rule_overrides_workspace_id_repository_id_id", x => new { x.workspace_id, x.repository_id, x.id });
                    table.ForeignKey(
                        name: "FK_intent_rule_overrides_development_intents_workspace_id_repo~",
                        columns: x => new { x.workspace_id, x.repository_id, x.development_intent_id },
                        principalTable: "development_intents",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_intent_rule_overrides_pull_requests_workspace_id_repository~",
                        columns: x => new { x.workspace_id, x.repository_id, x.pull_request_id },
                        principalTable: "pull_requests",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_intent_rule_overrides_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_pull_request_id_status",
                table: "development_intents",
                columns: new[] { "pull_request_id", "status" });

            migrationBuilder.Sql("UPDATE development_intents SET intent_key = id;");

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_repository_id_intent_key_revision",
                table: "development_intents",
                columns: new[] { "repository_id", "intent_key", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_analyzer_version_status_lease_until_utc",
                table: "analysis_runs",
                columns: new[] { "analyzer_version", "status", "lease_until_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_findings_workspace_id_repository_id_override_id",
                table: "analysis_findings",
                columns: new[] { "workspace_id", "repository_id", "override_id" });

            migrationBuilder.CreateIndex(
                name: "IX_intent_rule_overrides_created_by",
                table: "intent_rule_overrides",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_intent_rule_overrides_pull_request_id_head_sha_policy_revis~",
                table: "intent_rule_overrides",
                columns: new[] { "pull_request_id", "head_sha", "policy_revision", "revoked_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_intent_rule_overrides_workspace_id_repository_id_developmen~",
                table: "intent_rule_overrides",
                columns: new[] { "workspace_id", "repository_id", "development_intent_id" });

            migrationBuilder.CreateIndex(
                name: "IX_intent_rule_overrides_workspace_id_repository_id_pull_reque~",
                table: "intent_rule_overrides",
                columns: new[] { "workspace_id", "repository_id", "pull_request_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_analysis_findings_intent_rule_overrides_workspace_id_reposi~",
                table: "analysis_findings",
                columns: new[] { "workspace_id", "repository_id", "override_id" },
                principalTable: "intent_rule_overrides",
                principalColumns: new[] { "workspace_id", "repository_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_analysis_findings_intent_rule_overrides_workspace_id_reposi~",
                table: "analysis_findings");

            migrationBuilder.DropTable(
                name: "intent_rule_overrides");

            migrationBuilder.DropIndex(
                name: "IX_development_intents_pull_request_id_status",
                table: "development_intents");

            migrationBuilder.DropIndex(
                name: "IX_development_intents_repository_id_intent_key_revision",
                table: "development_intents");

            migrationBuilder.DropIndex(
                name: "IX_analysis_runs_analyzer_version_status_lease_until_utc",
                table: "analysis_runs");

            migrationBuilder.DropIndex(
                name: "IX_analysis_findings_workspace_id_repository_id_override_id",
                table: "analysis_findings");

            migrationBuilder.DropColumn(
                name: "base_branch",
                table: "pull_requests");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                table: "protection_rules");

            migrationBuilder.DropColumn(
                name: "title",
                table: "protection_rules");

            migrationBuilder.DropColumn(
                name: "definition_json",
                table: "development_intents");

            migrationBuilder.DropColumn(
                name: "intent_key",
                table: "development_intents");

            migrationBuilder.DropColumn(
                name: "issue_number",
                table: "development_intents");

            migrationBuilder.DropColumn(
                name: "target_branch",
                table: "development_intents");

            migrationBuilder.DropColumn(
                name: "title",
                table: "development_intents");

            migrationBuilder.DropColumn(
                name: "intent_attempts",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "intent_evidence_json",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "intent_inputs_json",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "intent_verdict",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "lease_id",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "lease_until_utc",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "merge_base_sha",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "base_sha",
                table: "analysis_findings");

            migrationBuilder.DropColumn(
                name: "detection_status",
                table: "analysis_findings");

            migrationBuilder.DropColumn(
                name: "head_sha",
                table: "analysis_findings");

            migrationBuilder.DropColumn(
                name: "override_id",
                table: "analysis_findings");

            migrationBuilder.DropColumn(
                name: "remediation",
                table: "analysis_findings");

            migrationBuilder.AlterColumn<Guid>(
                name: "pull_request_id",
                table: "development_intents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_development_intents_pull_request_id_revision",
                table: "development_intents",
                columns: new[] { "pull_request_id", "revision" },
                unique: true);
        }
    }
}
