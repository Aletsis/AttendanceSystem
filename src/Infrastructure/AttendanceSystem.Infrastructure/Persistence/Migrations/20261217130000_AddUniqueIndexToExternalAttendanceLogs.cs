using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AttendanceSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Agrega índice de consulta en <c>CheckTime</c> e índice único en <c>(BranchCode, EmployeeId, CheckTime)</c>
    /// sobre <c>ExternalAttendanceLogs</c>, eliminando previamente duplicados locales (conservando primero los ya transferidos).
    /// </summary>
    public partial class AddUniqueIndexToExternalAttendanceLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM ""ExternalAttendanceLogs"" d
USING (
    SELECT ""Id"", ROW_NUMBER() OVER (
        PARTITION BY ""BranchCode"", ""EmployeeId"", ""CheckTime""
        ORDER BY CASE WHEN ""StatusId"" = 2 THEN 0 ELSE 1 END, ""CreatedAt"", ""Id"") AS rn
    FROM ""ExternalAttendanceLogs""
) r
WHERE d.""Id"" = r.""Id"" AND r.rn > 1;");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalAttendanceLogs_CheckTime",
                table: "ExternalAttendanceLogs",
                column: "CheckTime");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalAttendanceLogs_BranchCode_EmployeeId_CheckTime",
                table: "ExternalAttendanceLogs",
                columns: new[] { "BranchCode", "EmployeeId", "CheckTime" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExternalAttendanceLogs_CheckTime",
                table: "ExternalAttendanceLogs");

            migrationBuilder.DropIndex(
                name: "IX_ExternalAttendanceLogs_BranchCode_EmployeeId_CheckTime",
                table: "ExternalAttendanceLogs");
        }
    }
}
