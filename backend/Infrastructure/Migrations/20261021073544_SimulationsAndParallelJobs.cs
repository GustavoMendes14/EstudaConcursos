using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EstudaConcursos.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SimulationsAndParallelJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FinishedAt",
                table: "Sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GenerationJobId",
                table: "Sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SimulationPlan",
                table: "Sessions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "StartedAt",
                table: "Sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Checkpoint",
                table: "Jobs",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseId",
                table: "Jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_GenerationJobId",
                table: "Sessions",
                column: "GenerationJobId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs",
                columns: new[] { "UserId", "ContestId", "Kind" },
                unique: true,
                filter: "\"ParentJobId\" IS NULL AND \"Kind\" IN (3,4,6) AND \"Status\" IN (0,1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Sessions_GenerationJobId",
                table: "Sessions");

            migrationBuilder.DropIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "FinishedAt",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "GenerationJobId",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "SimulationPlan",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "Checkpoint",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "LeaseId",
                table: "Jobs");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs",
                columns: new[] { "UserId", "ContestId", "Kind" },
                unique: true,
                filter: "\"ParentJobId\" IS NULL AND \"Kind\" IN (3,4) AND \"Status\" IN (0,1)");
        }
    }
}
