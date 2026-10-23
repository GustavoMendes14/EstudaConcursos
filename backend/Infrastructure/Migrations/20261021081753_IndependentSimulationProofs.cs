using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EstudaConcursos.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IndependentSimulationProofs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs",
                columns: new[] { "UserId", "ContestId", "Kind" },
                unique: true,
                filter: "\"ParentJobId\" IS NULL AND \"Kind\" IN (3,4) AND \"Status\" IN (0,1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_UserId_ContestId_Kind",
                table: "Jobs",
                columns: new[] { "UserId", "ContestId", "Kind" },
                unique: true,
                filter: "\"ParentJobId\" IS NULL AND \"Kind\" IN (3,4,6) AND \"Status\" IN (0,1)");
        }
    }
}
