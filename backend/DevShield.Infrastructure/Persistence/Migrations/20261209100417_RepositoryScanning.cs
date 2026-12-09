using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RepositoryScanning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "attempts",
                table: "repository_scans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "default_branch",
                table: "repository_scans",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "lease_id",
                table: "repository_scans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "lease_until_utc",
                table: "repository_scans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "progress",
                table: "repository_scans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "repository_name",
                table: "repository_scans",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "repository_owner",
                table: "repository_scans",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "repository_size_ki_b",
                table: "repository_scans",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<Guid>(
                name: "requested_by_user_id",
                table: "repository_scans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "retry_at_utc",
                table: "repository_scans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tree_sha",
                table: "repository_scans",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "label",
                table: "dependency_nodes",
                type: "character varying(600)",
                maxLength: 600,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "path",
                table: "dependency_nodes",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "evidence_kind",
                table: "dependency_edges",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "evidence_kind",
                table: "code_symbols",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "name",
                table: "code_symbols",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "repository_scan_endpoints",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    route = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    evidence_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repository_scan_endpoints", x => x.id);
                    table.ForeignKey(
                        name: "FK_repository_scan_endpoints_repository_scans_workspace_id_rep~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "repository_scan_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    blob_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    byte_count = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repository_scan_files", x => x.id);
                    table.ForeignKey(
                        name: "FK_repository_scan_files_repository_scans_workspace_id_reposit~",
                        columns: x => new { x.workspace_id, x.repository_id, x.repository_scan_id },
                        principalTable: "repository_scans",
                        principalColumns: new[] { "workspace_id", "repository_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scans_requested_by_user_id",
                table: "repository_scans",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_repository_scans_status_retry_at_utc_lease_until_utc",
                table: "repository_scans",
                columns: new[] { "status", "retry_at_utc", "lease_until_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_endpoints_repository_scan_id_id",
                table: "repository_scan_endpoints",
                columns: new[] { "repository_scan_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_endpoints_repository_scan_id_path_method_ro~",
                table: "repository_scan_endpoints",
                columns: new[] { "repository_scan_id", "path", "method", "route" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_endpoints_workspace_id_repository_id_reposi~",
                table: "repository_scan_endpoints",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_files_repository_scan_id_id",
                table: "repository_scan_files",
                columns: new[] { "repository_scan_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_files_repository_scan_id_path",
                table: "repository_scan_files",
                columns: new[] { "repository_scan_id", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_repository_scan_files_workspace_id_repository_id_repository~",
                table: "repository_scan_files",
                columns: new[] { "workspace_id", "repository_id", "repository_scan_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_repository_scans_users_requested_by_user_id",
                table: "repository_scans",
                column: "requested_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_repository_scans_users_requested_by_user_id",
                table: "repository_scans");

            migrationBuilder.DropTable(
                name: "repository_scan_endpoints");

            migrationBuilder.DropTable(
                name: "repository_scan_files");

            migrationBuilder.DropIndex(
                name: "IX_repository_scans_requested_by_user_id",
                table: "repository_scans");

            migrationBuilder.DropIndex(
                name: "IX_repository_scans_status_retry_at_utc_lease_until_utc",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "attempts",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "default_branch",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "lease_id",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "lease_until_utc",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "progress",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "repository_name",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "repository_owner",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "repository_size_ki_b",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "requested_by_user_id",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "retry_at_utc",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "tree_sha",
                table: "repository_scans");

            migrationBuilder.DropColumn(
                name: "label",
                table: "dependency_nodes");

            migrationBuilder.DropColumn(
                name: "path",
                table: "dependency_nodes");

            migrationBuilder.DropColumn(
                name: "evidence_kind",
                table: "dependency_edges");

            migrationBuilder.DropColumn(
                name: "evidence_kind",
                table: "code_symbols");

            migrationBuilder.DropColumn(
                name: "name",
                table: "code_symbols");
        }
    }
}
