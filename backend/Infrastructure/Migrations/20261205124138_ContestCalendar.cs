using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EstudaConcursos.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestCalendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CalendarJson",
                table: "Notices",
                type: "text",
                nullable: false,
                defaultValue: "{}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CalendarJson",
                table: "Notices");
        }
    }
}
