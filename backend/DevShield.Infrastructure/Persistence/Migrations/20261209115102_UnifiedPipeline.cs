using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevShield.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnifiedPipeline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "artifact_json",
                table: "regression_test_results",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "check_attempts",
                table: "analysis_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "check_retry_at_utc",
                table: "analysis_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "check_state",
                table: "analysis_runs",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pipeline_attempts",
                table: "analysis_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "pipeline_input_key",
                table: "analysis_runs",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pipeline_inputs_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pipeline_progress",
                table: "analysis_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "pipeline_risk_level",
                table: "analysis_runs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pipeline_summary_json",
                table: "analysis_runs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_runs_analyzer_version_check_retry_at_utc_check_sta~",
                table: "analysis_runs",
                columns: new[] { "analyzer_version", "check_retry_at_utc", "check_state" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_analysis_runs_analyzer_version_check_retry_at_utc_check_sta~",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "artifact_json",
                table: "regression_test_results");

            migrationBuilder.DropColumn(
                name: "check_attempts",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "check_retry_at_utc",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "check_state",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_attempts",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_input_key",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_inputs_json",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_progress",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_risk_level",
                table: "analysis_runs");

            migrationBuilder.DropColumn(
                name: "pipeline_summary_json",
                table: "analysis_runs");
        }
    }
}
