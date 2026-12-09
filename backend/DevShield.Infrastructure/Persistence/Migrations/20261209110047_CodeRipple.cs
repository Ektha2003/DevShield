using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CodeRipple : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "impact_attempts",
                table: "analysis_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "impact_inputs_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "impact_result_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "consumer_mappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer_repository_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    route = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    consumer_path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    removed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consumer_mappings", x => x.id);
                    table.CheckConstraint("ck_consumer_mappings_distinct_repositories", "repository_id <> consumer_repository_id");
                    table.ForeignKey(
                        name: "FK_consumer_mappings_repositories_workspace_id_consumer_reposi~",
                        columns: x => new { x.workspace_id, x.consumer_repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_consumer_mappings_repositories_workspace_id_repository_id",
                        columns: x => new { x.workspace_id, x.repository_id },
                        principalTable: "repositories",
                        principalColumns: new[] { "workspace_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_consumer_mappings_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_consumer_mappings_created_by",
                table: "consumer_mappings",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_consumer_mappings_workspace_id_consumer_repository_id",
                table: "consumer_mappings",
                columns: new[] { "workspace_id", "consumer_repository_id" });

            migrationBuilder.CreateIndex(
                name: "IX_consumer_mappings_workspace_id_repository_id_consumer_repos~",
                table: "consumer_mappings",
                columns: new[] { "workspace_id", "repository_id", "consumer_repository_id", "method", "route", "consumer_path" },
                unique: true,
                filter: "removed_at_utc IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consumer_mappings");

            migrationBuilder.DropColumn(
                name: "impact_attempts",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "impact_inputs_json",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "impact_result_json",
                table: "analysis_runs");
        }
    }
}
