using System.Text;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Reports;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Infrastructure.Services;
using ClosedXML.Excel;
using FluentAssertions;
using QuestPDF.Helpers;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class ReportExportServiceExtendedTests
{
    private readonly ReportExportService _sut = new();
    private static readonly DateTime Day1 = new(2026, 10, 5); // Lunes
    private static readonly DateTime Day2 = new(2026, 10, 6);
    private static readonly DateTime Day3 = new(2026, 10, 7);

    private static IXLWorksheet OpenFirstSheet(byte[] bytes)
    {
        bytes.Should().NotBeEmpty();
        using var ms = new MemoryStream(bytes);
        var wb = new XLWorkbook(ms);
        return wb.Worksheets.First();
    }

    private static AttendanceReportViewDto SampleRecord(
        string empId = "10",
        string empName = "Juan Perez",
        DateTime? date = null,
        bool isAbsent = false,
        bool isRestDay = false,
        bool workedOnRest = false,
        int lateMinutes = 0,
        int workedMinutes = 480,
        int roundedOvertimeMinutes = 0,
        TimeSpan? schedIn = null,
        TimeSpan? schedOut = null,
        DateTime? actualIn = null,
        DateTime? actualOut = null,
        ShiftType shiftType = ShiftType.Matutino,
        string? note = null)
    {
        var d = date ?? Day1;
        return new AttendanceReportViewDto
        {
            EmployeeId = empId,
            EmployeeName = empName,
            DepartmentName = "Operaciones",
            PositionName = "Operador",
            BranchName = "Matriz",
            Date = d,
            ShiftType = shiftType,
            ScheduledCheckIn = schedIn,
            ScheduledCheckOut = schedOut,
            ActualCheckIn = actualIn,
            ActualCheckOut = actualOut,
            HasPunches = actualIn.HasValue || actualOut.HasValue,
            TotalWorkedMinutes = workedMinutes,
            OvertimeMinutes = roundedOvertimeMinutes,
            IsAbsent = isAbsent,
            IsRestDay = isRestDay,
            WorkedOnRestDay = workedOnRest,
            LateMinutes = lateMinutes,
            AttendanceNote = note
        };
    }

    [Fact]
    public void GenerateExcel_SingleDay_SortsNumericAndNonNumeric_HandlesNextDayPunchAndInvalidLogo()
    {
        var data = new[]
        {
            SampleRecord(empId: "ABC", empName: "Alpha", actualIn: Day1.AddHours(8), actualOut: Day1.AddDays(1).AddHours(1),
                schedIn: new TimeSpan(8, 0, 0), schedOut: new TimeSpan(16, 0, 0),
                workedMinutes: 0, roundedOvertimeMinutes: 90, isAbsent: true, workedOnRest: true, lateMinutes: 15, note: null),
            SampleRecord(empId: "2", empName: "Dos", actualIn: null, actualOut: null,
                workedMinutes: 480, roundedOvertimeMinutes: 0, isAbsent: false, workedOnRest: false, lateMinutes: 0, note: "Ok"),
            SampleRecord(empId: "10", empName: "Diez", actualIn: Day1.AddHours(8), actualOut: Day1.AddHours(16))
        };

        // Invalid logo bytes exercise the catch block in SetupHeader
        var bytes = _sut.GenerateExcel(data, Day1, Day1, "Empresa SA", new byte[] { 1, 2, 3, 4 });
        var sheet = OpenFirstSheet(bytes);

        sheet.Name.Should().Be("Reporte Diario");
        sheet.Cell(5, 1).GetString().Should().Be("2");
        sheet.Cell(6, 1).GetString().Should().Be("10");
        sheet.Cell(7, 1).GetString().Should().Be("ABC");
        sheet.Cell(7, 6).GetString().Should().Contain("06/10/2026");
        sheet.Cell(7, 7).GetString().Should().Be("00:00");
        sheet.Cell(7, 8).GetString().Should().Be("01:30");
        sheet.Cell(7, 10).GetString().Should().Be("1FINJ");
        sheet.Cell(7, 11).GetString().Should().Be("1DFT");
        sheet.Cell(7, 12).GetString().Should().Be("1RET");
    }

    [Fact]
    public void GenerateExcel_SingleDay_WithValidLogo_EmbedsPicture()
    {
        var logo = Placeholders.Image(100, 100);
        var bytes = _sut.GenerateExcel(new[] { SampleRecord() }, Day1, Day1, "Empresa SA", logo);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        wb.Worksheets.First().Pictures.Should().HaveCount(1);
    }

    [Fact]
    public void GenerateExcel_DetailedPeriod_HandlesMissingDatesAndAllIndicators()
    {
        var data = new[]
        {
            SampleRecord(empId: "1", date: Day1, schedIn: new TimeSpan(8, 0, 0), schedOut: new TimeSpan(17, 0, 0),
                actualIn: Day1.AddHours(8).AddMinutes(10), actualOut: Day1.AddHours(18),
                workedMinutes: 530, roundedOvertimeMinutes: 60, isAbsent: false, workedOnRest: true, lateMinutes: 10),
            // Day2 intentionally omitted for empId "1" to exercise missing-date blank fill
            SampleRecord(empId: "1", date: Day3, isAbsent: true, workedMinutes: 0)
        };

        var bytes = _sut.GenerateExcel(data, Day1, Day3, "Empresa", null, detailed: true);
        var sheet = OpenFirstSheet(bytes);

        sheet.Name.Should().Be("Detallado");
        sheet.Cell(5, 1).GetString().Should().Be("1");
        sheet.Cell(5, 6).GetString().Should().Be("08:00");
        sheet.Cell(5, 7).GetString().Should().Be("17:00");
        // Day2 columns should be empty strings
        sheet.Cell(5, 15).GetString().Should().BeEmpty();
    }

    [Fact]
    public void GenerateExcel_SummaryPeriod_HandlesNullSchedulesAndOvertime()
    {
        var data = new[]
        {
            SampleRecord(empId: "5", date: Day1, workedMinutes: 480, roundedOvertimeMinutes: 120, lateMinutes: 5),
            SampleRecord(empId: "5", date: Day2, isAbsent: true, workedMinutes: 0)
        };

        var bytes = _sut.GenerateExcel(data, Day1, Day2, "Empresa", Placeholders.Image(60, 60), detailed: false);
        var sheet = OpenFirstSheet(bytes);

        sheet.Name.Should().Be("Resumido");
        sheet.Cell(5, 3).GetString().Should().Be("--:--");
        sheet.Cell(5, 4).GetString().Should().Be("--:--");
        sheet.Cell(5, 5).GetString().Should().Be("1");
        sheet.Cell(5, 6).GetString().Should().Be("08:00");
        sheet.Cell(5, 7).GetString().Should().Be("02:00");
        sheet.Cell(5, 8).GetString().Should().Be("1");
        sheet.Cell(5, 10).GetString().Should().Be("1");
    }

    [Fact]
    public void GeneratePdf_MultiDayAndSingleDay_WithAndWithoutLogo_ProducesValidPdf()
    {
        var data = new[]
        {
            SampleRecord(empId: "1", date: Day1, schedIn: new TimeSpan(9, 0, 0), schedOut: new TimeSpan(18, 0, 0),
                actualIn: Day1.AddHours(9).AddMinutes(15), actualOut: Day1.AddHours(19),
                workedMinutes: 585, roundedOvertimeMinutes: 60, lateMinutes: 15, workedOnRest: true),
            SampleRecord(empId: "1", date: Day2, isAbsent: true, workedMinutes: 0, roundedOvertimeMinutes: 0),
            SampleRecord(empId: "2", date: Day1, workedMinutes: 480, roundedOvertimeMinutes: 0)
        };

        var pdfMulti = _sut.GeneratePdf(data, Day1, Day2, "Empresa SA", Placeholders.Image(80, 80));
        var pdfSingle = _sut.GeneratePdf(new[] { data[0] }, Day1, Day1, "Empresa SA", null);

        Encoding.ASCII.GetString(pdfMulti, 0, 4).Should().Be("%PDF");
        Encoding.ASCII.GetString(pdfSingle, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public void GenerateBranchesExcel_WritesHeadersAndRows()
    {
        var branches = new[]
        {
            new BranchDto(Guid.NewGuid(), "S01", "Matriz", "Calle 1", false, null),
            new BranchDto(Guid.NewGuid(), "S02", "Norte", "Calle 2", true, "https://norte.example.com")
        };

        var sheet = OpenFirstSheet(_sut.GenerateBranchesExcel(branches));
        sheet.Name.Should().Be("Sucursales");
        sheet.Cell(2, 1).GetString().Should().Be("S01");
        sheet.Cell(2, 4).GetString().Should().Be("No");
        sheet.Cell(3, 4).GetString().Should().Be("Sí");
        sheet.Cell(3, 5).GetString().Should().Be("https://norte.example.com");
    }

    [Fact]
    public void GenerateDepartmentsExcel_WritesHeadersAndRows()
    {
        var depts = new[]
        {
            new DepartmentDto(Guid.NewGuid(), "RH", "Recursos Humanos"),
            new DepartmentDto(Guid.NewGuid(), "TI", "Tecnología")
        };

        var sheet = OpenFirstSheet(_sut.GenerateDepartmentsExcel(depts));
        sheet.Name.Should().Be("Departamentos");
        sheet.Cell(2, 1).GetString().Should().Be("RH");
        sheet.Cell(3, 2).GetString().Should().Be("Tecnología");
    }

    [Fact]
    public void GenerateEmployeesExcel_WritesAllColumns()
    {
        var employees = new[]
        {
            new EmployeeDto
            {
                Id = "1001",
                FirstName = "Ana",
                LastName = "Lopez",
                Curp = "LOXA950512MDFRNS01",
                Email = "ana@example.com",
                PhoneNumber = "5551234",
                HireDate = new DateTime(2025, 1, 15),
                Gender = Gender.Female,
                BranchName = "Matriz",
                DepartmentName = "Ventas",
                PositionName = "Ejecutiva",
                ScheduleName = "Matutino",
                RestDayName = "Domingo"
            }
        };

        var sheet = OpenFirstSheet(_sut.GenerateEmployeesExcel(employees));
        sheet.Name.Should().Be("Empleados");
        sheet.Cell(2, 1).GetString().Should().Be("1001");
        sheet.Cell(2, 2).GetString().Should().Be("Ana");
        sheet.Cell(2, 6).GetString().Should().Be("15/01/2025");
        sheet.Cell(2, 12).GetString().Should().Be("Domingo");
        sheet.Cell(1, 13).GetString().Should().Be("CURP");
        sheet.Cell(2, 13).GetString().Should().Be("LOXA950512MDFRNS01");
    }

    [Fact]
    public void GeneratePositionsExcel_WritesHeadersAndRows()
    {
        var positions = new[]
        {
            new PositionDto(Guid.NewGuid(), "Gerente", "Admin", 25000m, true),
            new PositionDto(Guid.NewGuid(), "Auxiliar", "Soporte", 12000m, false)
        };

        var sheet = OpenFirstSheet(_sut.GeneratePositionsExcel(positions));
        sheet.Name.Should().Be("Puestos");
        sheet.Cell(2, 1).GetString().Should().Be("Gerente");
        sheet.Cell(2, 3).GetValue<decimal>().Should().Be(25000m);
    }

    [Fact]
    public void GenerateAttendanceCardsPdf_CoversNoOvertime_NoObservations_SingleEmployeeHalfPage_AndNormalShift()
    {
        var data = new Dictionary<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>>
        {
            [("50", "Solo Uno")] = new()
            {
                SampleRecord(empId: "50", date: Day1, schedIn: new TimeSpan(8, 0, 0), schedOut: new TimeSpan(16, 0, 0),
                    actualIn: Day1.AddHours(8), actualOut: Day1.AddHours(16), roundedOvertimeMinutes: 0),
                new AttendanceReportViewDto
                {
                    EmployeeId = "50",
                    EmployeeName = "Solo Uno",
                    Date = Day2,
                    ShiftType = ShiftType.Matutino,
                    MissingCheckIn = true,
                    MissingCheckOut = true,
                    OvertimeMinutes = 90
                }
            }
        };

        var pdfNoOt = _sut.GenerateAttendanceCardsPdf(
            data, Day1, Day2, "Empresa", null,
            includeOvertime: false,
            observationKinds: CardObservationKinds.None);

        var pdfWithOt = _sut.GenerateAttendanceCardsPdf(
            data, Day1, Day2, "Empresa", null,
            includeOvertime: true,
            observationKinds: CardObservationKinds.All);

        Encoding.ASCII.GetString(pdfNoOt, 0, 4).Should().Be("%PDF");
        Encoding.ASCII.GetString(pdfWithOt, 0, 4).Should().Be("%PDF");
    }

    private static List<AdvancedReportSummaryDto> SampleAdvancedData() => new()
    {
        new AdvancedReportSummaryDto
        {
            EmployeeId = "101",
            EmployeeName = "Carlos",
            DepartmentName = "Ventas",
            PositionName = "Vendedor",
            BranchName = "Norte",
            Count = 2,
            TotalMetric = 240,
            Details = new List<AdvancedReportDetailDto>
            {
                new() { Date = Day1, IsAbsent = true, WorkedOnRestDay = true, LateMinutes = 20, OvertimeMinutes = 120 },
                new() { Date = Day2, IsAbsent = false, WorkedOnRestDay = false, LateMinutes = 0, OvertimeMinutes = 240 }, // > 180 -> HE2 + HE3
                new() { Date = Day3, IsAbsent = true, WorkedOnRestDay = true, LateMinutes = 10, OvertimeMinutes = 300 }
            }
        },
        new AdvancedReportSummaryDto
        {
            EmployeeId = "102",
            EmployeeName = "Maria",
            DepartmentName = "Ventas",
            PositionName = "Supervisora",
            BranchName = "Norte",
            Count = 1,
            TotalMetric = 60,
            Details = new List<AdvancedReportDetailDto>
            {
                new() { Date = Day1, IsAbsent = false, WorkedOnRestDay = false, LateMinutes = 0, OvertimeMinutes = 60 }
            }
        },
        new AdvancedReportSummaryDto
        {
            EmployeeId = "103",
            EmployeeName = "SinEventos",
            DepartmentName = "",
            PositionName = "Auxiliar",
            BranchName = "Sur",
            Count = 0,
            TotalMetric = 0,
            Details = new List<AdvancedReportDetailDto>
            {
                new() { Date = Day1, IsAbsent = false, WorkedOnRestDay = false, LateMinutes = 0, OvertimeMinutes = 0 }
            }
        }
    };

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void GenerateAdvancedAbsenceExcel_CoversAllModes(bool detailed, bool specificDate, bool showBranch)
    {
        var sheet = OpenFirstSheet(_sut.GenerateAdvancedAbsenceExcel(
            SampleAdvancedData(), Day1, Day3, detailed, specificDate, showBranch));

        sheet.Name.Should().Be("Faltas");
        sheet.RowCount().Should().BeGreaterThan(1);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void GenerateWorkedRestDayExcel_CoversAllModes(bool detailed, bool showBranch)
    {
        var sheet = OpenFirstSheet(_sut.GenerateWorkedRestDayExcel(
            SampleAdvancedData(), Day1, Day3, detailed, showBranch));

        sheet.Name.Should().Be("Descanso Trabajado");
        sheet.RowCount().Should().BeGreaterThan(1);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void GenerateLateArrivalExcel_CoversAllModes(bool detailed, bool specificDate, bool showBranch)
    {
        var sheet = OpenFirstSheet(_sut.GenerateLateArrivalExcel(
            SampleAdvancedData(), Day1, Day3, detailed, specificDate, showBranch));

        sheet.Name.Should().Be("Retardos");
        sheet.RowCount().Should().BeGreaterThan(1);
    }

    [Fact]
    public void GenerateOvertimeExcel_GroupByDepartment_MergesMultiEmployeeDepartmentsAndHandlesEmptyDept()
    {
        var data = SampleAdvancedData();
        data.Add(new AdvancedReportSummaryDto
        {
            EmployeeId = "104",
            EmployeeName = "SinDepto",
            DepartmentName = "",
            PositionName = "Externo",
            BranchName = "Sur",
            Count = 1,
            TotalMetric = 90
        });

        var sheet = OpenFirstSheet(_sut.GenerateOvertimeExcel(
            data, Day1, Day3, detailed: false, specificDate: false, showBranch: true, groupByDepartment: true));

        sheet.Name.Should().Be("Horas Extra");
        sheet.Cell(2, 4).GetString().Should().Be("Ventas");
        sheet.Cell(2, 6).GetString().Should().Be("05:00"); // 240 + 60 = 300 mins
        sheet.Cell(4, 4).GetString().Should().Be("Sin Departamento");
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public void GenerateOvertimeExcel_CoversSpecificDateSummaryAndDetailedPivotWithHe2AndHe3Cap(
        bool detailed, bool specificDate, bool showBranch)
    {
        // Include a 4-day sequence where HE2 hits the 9-hour (540 min) weekly cap and overflows into HE3-only day
        var data = new List<AdvancedReportSummaryDto>
        {
            new()
            {
                EmployeeId = "201",
                EmployeeName = "ExtraMax",
                DepartmentName = "Prod",
                PositionName = "Tec",
                BranchName = "Matriz",
                Count = 4,
                TotalMetric = 960,
                Details = new List<AdvancedReportDetailDto>
                {
                    new() { Date = Day1, OvertimeMinutes = 180 },             // 3h HE2 (acc 3h)
                    new() { Date = Day1.AddDays(1), OvertimeMinutes = 240 },  // 3h HE2 + 1h HE3 (acc 6h)
                    new() { Date = Day1.AddDays(2), OvertimeMinutes = 240 },  // 3h HE2 + 1h HE3 (acc 9h)
                    new() { Date = Day1.AddDays(3), OvertimeMinutes = 120 }   // 0h HE2 + 2h HE3 (cap reached!)
                }
            },
            new()
            {
                EmployeeId = "202",
                EmployeeName = "CeroExtra",
                DepartmentName = "Prod",
                PositionName = "Tec",
                BranchName = "Matriz",
                Count = 0,
                TotalMetric = 0,
                Details = new List<AdvancedReportDetailDto>()
            }
        };

        var sheet = OpenFirstSheet(_sut.GenerateOvertimeExcel(
            data, Day1, Day1.AddDays(3), detailed, specificDate, showBranch, groupByDepartment: false));

        sheet.Name.Should().Be("Horas Extra");
        sheet.RowCount().Should().BeGreaterThan(1);
    }

    [Fact]
    public void GenerateAttendanceLogsExcel_SortsByNumericIdThenStringThenCheckTime()
    {
        var logs = new[]
        {
            new AttendanceLogViewDto { EmployeeId = "Z1", EmployeeName = "Zeta", CheckTime = Day1.AddHours(9), EntryType = "Entrada" },
            new AttendanceLogViewDto { EmployeeId = "20", EmployeeName = "Veinte", CheckTime = Day1.AddHours(17), EntryType = "Salida" },
            new AttendanceLogViewDto { EmployeeId = "2", EmployeeName = "Dos", CheckTime = Day1.AddHours(18), EntryType = "Salida" },
            new AttendanceLogViewDto { EmployeeId = "2", EmployeeName = "Dos", CheckTime = Day1.AddHours(8), EntryType = "Entrada" }
        };

        var sheet = OpenFirstSheet(_sut.GenerateAttendanceLogsExcel(logs));
        sheet.Name.Should().Be("Logs de Asistencia");
        sheet.Cell(2, 1).GetString().Should().Be("2");
        sheet.Cell(2, 4).GetString().Should().Be("08:00:00");
        sheet.Cell(3, 1).GetString().Should().Be("2");
        sheet.Cell(3, 4).GetString().Should().Be("18:00:00");
        sheet.Cell(4, 1).GetString().Should().Be("20");
        sheet.Cell(5, 1).GetString().Should().Be("Z1");
    }

    [Fact]
    public void GenerateContpaqiNominaExport_GeneratesExpectedCsvLines()
    {
        var data = new[]
        {
            SampleRecord(empId: "10", date: Day1, isAbsent: true, isRestDay: false, lateMinutes: 15, roundedOvertimeMinutes: 90),
            SampleRecord(empId: "11", date: Day1, isAbsent: true, isRestDay: true, lateMinutes: 0, roundedOvertimeMinutes: 0)
        };

        var text = Encoding.UTF8.GetString(_sut.GenerateContpaqiNominaExport(data));

        text.Should().Contain("10,05/10/2026,1,1");
        text.Should().Contain("10,05/10/2026,2,1");
        text.Should().Contain("10,05/10/2026,3,1.5");
        text.Should().NotContain("11,");
    }

    [Fact]
    public void GenerateAspelNoiExport_GeneratesExpectedCsvLines()
    {
        var data = new[]
        {
            SampleRecord(empId: "10", date: Day1, isAbsent: true, isRestDay: false, lateMinutes: 15, roundedOvertimeMinutes: 90),
            SampleRecord(empId: "11", date: Day1, isAbsent: true, isRestDay: true, lateMinutes: 0, roundedOvertimeMinutes: 0)
        };

        var text = Encoding.UTF8.GetString(_sut.GenerateAspelNoiExport(data));

        text.Should().Contain("10,05/10/2026,F,1");
        text.Should().Contain("10,05/10/2026,R,1");
        text.Should().Contain("10,05/10/2026,HE,1.5");
        text.Should().NotContain("11,");
    }
}
