using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Agrega la columna nullable <c>Curp</c> (18 caracteres) e índice único parcial
    /// (<c>"Curp" IS NOT NULL</c>) sobre <c>Employees</c> para garantizar compatibilidad con empleados existentes
    /// sin CURP y unicidad para todos los registros con CURP capturada.
    /// </summary>
    public partial class AddCurpToEmployee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Curp",
                table: "Employees",
                type: "character varying(18)",
                maxLength: 18,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employees_Curp",
                table: "Employees",
                column: "Curp",
                unique: true,
                filter: "\"Curp\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Employees_Curp",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Curp",
                table: "Employees");
        }
    }
}
