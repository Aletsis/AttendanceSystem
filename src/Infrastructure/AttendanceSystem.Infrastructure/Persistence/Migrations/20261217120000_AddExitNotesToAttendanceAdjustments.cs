using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Agrega la columna JSON <c>ExitNotes</c> a <c>AttendanceAdjustments</c> para almacenar el motivo
    /// individual de cada salida temporal clasificada en una misma jornada.
    /// </summary>
    public partial class AddExitNotesToAttendanceAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExitNotes",
                table: "AttendanceAdjustments",
                type: "text",
                nullable: false,
                defaultValueSql: "'{}'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExitNotes",
                table: "AttendanceAdjustments");
        }
    }
}
