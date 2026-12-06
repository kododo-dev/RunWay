using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kododo.RunWay.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class JobQueueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_jobs_status",
                schema: "runway",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_status_modified_at",
                schema: "runway",
                table: "jobs",
                columns: new[] { "status", "modified_at" });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_status_priority_scheduled_at_id",
                schema: "runway",
                table: "jobs",
                columns: new[] { "status", "priority", "scheduled_at", "id" },
                descending: new[] { false, true, false, false });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_jobs_status_modified_at",
                schema: "runway",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_status_priority_scheduled_at_id",
                schema: "runway",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_status",
                schema: "runway",
                table: "jobs",
                column: "status");
        }
    }
}
