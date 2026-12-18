using System.Text;
using AttendanceSystem.Infrastructure.Services;
using ClosedXML.Excel;
using FluentAssertions;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class ImportServiceExtendedTests
{
    private readonly ImportService _sut = new();

    private static MemoryStream BuildWorkbook(Action<IXLWorksheet> populate, string sheetName = "Sheet1")
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheetName);
        populate(ws);
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static MemoryStream CorruptStream() => new(Encoding.UTF8.GetBytes("not-a-valid-xlsx"));

    [Fact]
    public async Task ParseAttendanceLogsAsync_UnsupportedExtension_ReturnsError()
    {
        using var ms = new MemoryStream();
        var result = await _sut.ParseAttendanceLogsAsync(ms, "logs.txt");
        result.Errors.Should().ContainSingle(e => e.Contains("no soportado"));
    }

    [Fact]
    public async Task ParseAttendanceLogsAsync_Excel_HandlesValidAndInvalidRowsAndTypes()
    {
        using var ms = BuildWorkbook(ws =>
        {
            ws.Cell(1, 1).Value = "ID";
            ws.Cell(1, 2).Value = "Fecha";
            ws.Cell(1, 3).Value = "Hora";

            // Row 2: DateTime date + TimeSpan time
            ws.Cell(2, 1).Value = "100";
            ws.Cell(2, 2).Value = new DateTime(2026, 10, 5);
            ws.Cell(2, 3).Value = new TimeSpan(8, 30, 0);

            // Row 3: String date + DateTime time
            ws.Cell(3, 1).Value = "101";
            ws.Cell(3, 2).Value = "2026-10-06";
            ws.Cell(3, 3).Value = new DateTime(2026, 10, 6, 17, 15, 0);

            // Row 4: String date + String time
            ws.Cell(4, 1).Value = "102";
            ws.Cell(4, 2).Value = "2026-10-07";
            ws.Cell(4, 3).Value = "09:45:00";

            // Row 5: Invalid date
            ws.Cell(5, 1).Value = "103";
            ws.Cell(5, 2).Value = "not-a-date";
            ws.Cell(5, 3).Value = "08:00:00";

            // Row 6: Invalid time
            ws.Cell(6, 1).Value = "104";
            ws.Cell(6, 2).Value = "2026-10-07";
            ws.Cell(6, 3).Value = "not-a-time";

            // Row 7: Empty EmployeeId
            ws.Cell(7, 1).Value = "";
            ws.Cell(7, 2).Value = "2026-10-07";
            ws.Cell(7, 3).Value = "08:00:00";
        });

        var result = await _sut.ParseAttendanceLogsAsync(ms, "logs.xlsx");

        result.ValidEntries.Should().HaveCount(3);
        result.ValidEntries[0].EmployeeId.Should().Be("100");
        result.ValidEntries[0].DateTime.Should().Be(new DateTime(2026, 10, 5, 8, 30, 0));
        result.ValidEntries[1].DateTime.Should().Be(new DateTime(2026, 10, 6, 17, 15, 0));
        result.ValidEntries[2].DateTime.Should().Be(new DateTime(2026, 10, 7, 9, 45, 0));
        result.Errors.Should().HaveCount(3);
    }

    [Fact]
    public async Task ParseAttendanceLogsAsync_Excel_EmptySheetAndCorruptStream()
    {
        using var empty = BuildWorkbook(_ => { });
        var emptyResult = await _sut.ParseAttendanceLogsAsync(empty, "empty.xlsx");
        emptyResult.ValidEntries.Should().BeEmpty();
        emptyResult.Errors.Should().BeEmpty();

        using var corrupt = CorruptStream();
        var corruptResult = await _sut.ParseAttendanceLogsAsync(corrupt, "bad.xlsx");
        corruptResult.Errors.Should().ContainSingle(e => e.Contains("Error leyendo Excel"));
    }

    [Fact]
    public async Task ParseAttendanceLogsAsync_Csv_HandlesValidInvalidAndShortLines()
    {
        var csv = string.Join("\n",
            "EmployeeId,Date,Time",
            "100,2026-10-05,08:15:00",
            "short-line",
            "101,invalid-date,08:00:00",
            "102,2026-10-05,invalid-time",
            ",2026-10-05,09:00:00");

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var result = await _sut.ParseAttendanceLogsAsync(ms, "logs.csv");

        result.ValidEntries.Should().ContainSingle();
        result.ValidEntries[0].EmployeeId.Should().Be("100");
        result.ValidEntries[0].DateTime.Should().Be(new DateTime(2026, 10, 5, 8, 15, 0));
        result.Errors.Should().HaveCount(3);
    }

    [Fact]
    public async Task ParseBranchesAsync_EmptyAndCorruptAndBlankRows()
    {
        using var empty = BuildWorkbook(_ => { });
        (await _sut.ParseBranchesAsync(empty)).ValidEntries.Should().BeEmpty();

        using var corrupt = CorruptStream();
        (await _sut.ParseBranchesAsync(corrupt)).Errors.Should().ContainSingle(e => e.Contains("Error leyendo Excel"));

        using var blank = BuildWorkbook(ws =>
        {
            ws.Cell(1, 1).Value = "Código";
            ws.Cell(1, 2).Value = "Nombre";
            ws.Cell(2, 1).Value = "";
            ws.Cell(2, 2).Value = "SinCodigo";
        });
        (await _sut.ParseBranchesAsync(blank)).ValidEntries.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseDepartmentsAsync_ValidBlankEmptyAndCorrupt()
    {
        using var ms = BuildWorkbook(ws =>
        {
            ws.Cell(1, 1).Value = "Nombre";
            ws.Cell(1, 2).Value = "Descripción";
            ws.Cell(2, 1).Value = "Ventas";
            ws.Cell(2, 2).Value = "Área comercial";
            ws.Cell(3, 1).Value = "";
            ws.Cell(3, 2).Value = "Ignored";
        });

        var result = await _sut.ParseDepartmentsAsync(ms);
        result.Errors.Should().BeEmpty();
        result.ValidEntries.Should().ContainSingle();
        result.ValidEntries[0].Name.Should().Be("Ventas");
        result.ValidEntries[0].Description.Should().Be("Área comercial");

        using var empty = BuildWorkbook(_ => { });
        (await _sut.ParseDepartmentsAsync(empty)).ValidEntries.Should().BeEmpty();

        using var corrupt = CorruptStream();
        (await _sut.ParseDepartmentsAsync(corrupt)).Errors.Should().ContainSingle();
    }

    [Fact]
    public async Task ParsePositionsAsync_ValidNonNumericSalaryBlankEmptyAndCorrupt()
    {
        using var ms = BuildWorkbook(ws =>
        {
            ws.Cell(1, 1).Value = "Nombre";
            ws.Cell(1, 2).Value = "Descripción";
            ws.Cell(1, 3).Value = "Sueldo Base";

            ws.Cell(2, 1).Value = "Analista";
            ws.Cell(2, 2).Value = "Datos";
            ws.Cell(2, 3).Value = 18500.50m;

            ws.Cell(3, 1).Value = "Becario";
            ws.Cell(3, 2).Value = "Apoyo";
            ws.Cell(3, 3).Value = "N/A";

            ws.Cell(4, 1).Value = "";
            ws.Cell(4, 2).Value = "Ignored";
        });

        var result = await _sut.ParsePositionsAsync(ms);
        result.Errors.Should().BeEmpty();
        result.ValidEntries.Should().HaveCount(2);
        result.ValidEntries[0].BaseSalary.Should().Be(18500.50m);
        result.ValidEntries[1].BaseSalary.Should().Be(0m);

        using var empty = BuildWorkbook(_ => { });
        (await _sut.ParsePositionsAsync(empty)).ValidEntries.Should().BeEmpty();

        using var corrupt = CorruptStream();
        (await _sut.ParsePositionsAsync(corrupt)).Errors.Should().ContainSingle();
    }

    [Fact]
    public async Task ParseEmployeesAsync_CoversValidDatesFallbackMissingScheduleAndErrors()
    {
        using var ms = BuildWorkbook(ws =>
        {
            ws.Cell(1, 1).Value = "ID";
            ws.Cell(1, 10).Value = "Horario";
            ws.Cell(1, 11).Value = "CURP";

            // Row 2: Valid with DateTime hireDate
            ws.Cell(2, 1).Value = "1001";
            ws.Cell(2, 2).Value = "Juan";
            ws.Cell(2, 3).Value = "Perez";
            ws.Cell(2, 4).Value = "juan@test.com";
            ws.Cell(2, 5).Value = "Matriz";
            ws.Cell(2, 6).Value = "TI";
            ws.Cell(2, 7).Value = "Dev";
            ws.Cell(2, 8).Value = new DateTime(2024, 5, 1);
            ws.Cell(2, 9).Value = "Male";
            ws.Cell(2, 10).Value = " Matutino ";
            ws.Cell(2, 11).Value = " pelj900115hdfrns01 ";

            // Row 3: String invalid hireDate -> defaults to Today
            ws.Cell(3, 1).Value = "1002";
            ws.Cell(3, 2).Value = "Ana";
            ws.Cell(3, 3).Value = "Lopez";
            ws.Cell(3, 8).Value = "bad-date";
            ws.Cell(3, 10).Value = "Vespertino";
            ws.Cell(3, 11).Value = "LOXA950512MDFRNS01";

            // Row 4: Missing schedule -> error
            ws.Cell(4, 1).Value = "1003";
            ws.Cell(4, 2).Value = "Luis";
            ws.Cell(4, 10).Value = "";
            ws.Cell(4, 11).Value = "RALL880320HDFRNS01";

            // Row 5: Blank ID -> skipped
            ws.Cell(5, 1).Value = "";
            ws.Cell(5, 2).Value = "Skip";

            // Row 6: Missing CURP -> error
            ws.Cell(6, 1).Value = "1004";
            ws.Cell(6, 2).Value = "Carlos";
            ws.Cell(6, 10).Value = "Matutino";
            ws.Cell(6, 11).Value = "";
        });

        var result = await _sut.ParseEmployeesAsync(ms);
        result.ValidEntries.Should().HaveCount(2);
        result.ValidEntries[0].ScheduleName.Should().Be("Matutino");
        result.ValidEntries[0].Curp.Should().Be("PELJ900115HDFRNS01");
        result.ValidEntries[0].HireDate.Should().Be(new DateTime(2024, 5, 1));
        result.ValidEntries[1].HireDate.Should().Be(DateTime.Today);
        result.ValidEntries[1].Curp.Should().Be("LOXA950512MDFRNS01");
        result.Errors.Should().Contain(e => e.Contains("1003"));
        result.Errors.Should().Contain(e => e.Contains("1004") && e.Contains("CURP"));

        using var empty = BuildWorkbook(_ => { });
        (await _sut.ParseEmployeesAsync(empty)).ValidEntries.Should().BeEmpty();

        using var corrupt = CorruptStream();
        (await _sut.ParseEmployeesAsync(corrupt)).Errors.Should().ContainSingle();
    }

    [Fact]
    public void GenerateTemplates_AllFiveProduceValidExcelWorkbooks()
    {
        var templates = new (byte[] Bytes, string ExpectedSheet)[]
        {
            (_sut.GenerateAttendanceLogsTemplate(), "Logs"),
            (_sut.GenerateBranchesTemplate(), "Sucursales"),
            (_sut.GenerateDepartmentsTemplate(), "Departamentos"),
            (_sut.GeneratePositionsTemplate(), "Puestos"),
            (_sut.GenerateEmployeesTemplate(), "Empleados")
        };

        foreach (var (bytes, expectedSheet) in templates)
        {
            bytes.Should().NotBeEmpty();
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            wb.Worksheets.First().Name.Should().Be(expectedSheet);
        }
    }
}
