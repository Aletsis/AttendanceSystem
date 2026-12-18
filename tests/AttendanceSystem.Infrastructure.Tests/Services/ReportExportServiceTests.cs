using System.Text;
using System.Text.RegularExpressions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Infrastructure.Services;
using ClosedXML.Excel;
using FluentAssertions;
using QuestPDF.Helpers;
using Xunit;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class ReportExportServiceTests
{
    private static readonly DateTime Sunday4 = new(2026, 10, 4);

    private static AttendanceReportViewDto Day(DateTime date, bool workedOnRest, bool hasPunches, int workedMinutes = 0, string? note = null) => new()
    {
        EmployeeId = "100",
        EmployeeName = "Empleado Uno",
        Date = date,
        IsRestDay = true,
        WorkedOnRestDay = workedOnRest,
        HasPunches = hasPunches,
        ActualCheckIn = hasPunches ? date.AddHours(9) : null,
        TotalWorkedMinutes = workedMinutes,
        AttendanceNote = note
    };

    private static IXLWorksheet Sheet(byte[] bytes) => new XLWorkbook(new MemoryStream(bytes)).Worksheets.First();

    [Fact]
    public void SummaryExcel_CountsRestDaysWorked_AndSundaysWithAnyPunch()
    {
        var data = new[]
        {
            Day(Sunday4, workedOnRest: true, hasPunches: true, workedMinutes: 480),
            Day(Sunday4.AddDays(7), workedOnRest: true, hasPunches: true),   // sólo entrada
            Day(Sunday4.AddDays(14), workedOnRest: false, hasPunches: false) // descanso sin marcajes
        };

        var sheet = Sheet(new ReportExportService().GenerateExcel(data, Sunday4, Sunday4.AddDays(14), "Empresa", null));

        sheet.Cell(4, 5).GetString().Should().Be("Días Laborados");
        sheet.Cell(5, 5).GetString().Should().Be("2", "descansos trabajados y checadas incompletas cuentan como días laborados");
        sheet.Cell(5, 9).GetString().Should().Be("2", "columna Descanso: número de descansos trabajados");
        sheet.Cell(5, 11).GetString().Should().Be("2", "prima dominical: domingos con al menos un marcaje");
    }

    [Fact]
    public void SummaryExcel_CountsWorkedDays_IncludingWorkedRestAndIncompletePunches_ExcludingAbsencesAndUnworkedRests()
    {
        var data = new[]
        {
            // Día normal completo -> cuenta
            new AttendanceReportViewDto
            {
                EmployeeId = "100", EmployeeName = "Empleado Uno", Date = Sunday4.AddDays(1),
                HasPunches = true, ActualCheckIn = Sunday4.AddDays(1).AddHours(8), ActualCheckOut = Sunday4.AddDays(1).AddHours(17),
                TotalWorkedMinutes = 480
            },
            // Día con checada incompleta (solo entrada, 0 min trabajados) -> cuenta
            new AttendanceReportViewDto
            {
                EmployeeId = "100", EmployeeName = "Empleado Uno", Date = Sunday4.AddDays(2),
                HasPunches = true, ActualCheckIn = Sunday4.AddDays(2).AddHours(8), MissingCheckOut = true,
                TotalWorkedMinutes = 0
            },
            // Descanso laborado -> cuenta
            Day(Sunday4, workedOnRest: true, hasPunches: true, workedMinutes: 300),
            // Descanso no laborado -> NO cuenta
            Day(Sunday4.AddDays(7), workedOnRest: false, hasPunches: false, workedMinutes: 0),
            // Falta -> NO cuenta
            new AttendanceReportViewDto
            {
                EmployeeId = "100", EmployeeName = "Empleado Uno", Date = Sunday4.AddDays(3),
                IsAbsent = true, HasPunches = false, TotalWorkedMinutes = 0
            }
        };

        var sheet = Sheet(new ReportExportService().GenerateExcel(data, Sunday4, Sunday4.AddDays(7), "Empresa", null));

        sheet.Cell(4, 5).GetString().Should().Be("Días Laborados");
        sheet.Cell(5, 5).GetString().Should().Be("3");
        sheet.Cell(5, 8).GetString().Should().Be("1", "faltas");
        sheet.Cell(5, 9).GetString().Should().Be("1", "descansos trabajados");
    }

    [Fact]
    public void DailyExcel_UsesTheStoredWorkedTime_AndShowsTheNotes()
    {
        var day = Day(Sunday4, workedOnRest: true, hasPunches: true, workedMinutes: 450, note: "Comida de 30 min — 30 min descontados");

        var sheet = Sheet(new ReportExportService().GenerateExcel(new[] { day }, Sunday4, Sunday4, "Empresa", null));

        sheet.Cell(4, 13).GetString().Should().Be("Notas");
        sheet.Cell(5, 7).GetString().Should().Be("07:30");
        sheet.Cell(5, 13).GetString().Should().Be("Comida de 30 min — 30 min descontados");
    }

    // Peor caso de una tarjeta: turno partido, logo y varias observaciones todos los días.
    private static List<AttendanceReportViewDto> CrowdedSplitDays(string employeeId, int count) => Enumerable.Range(0, count).Select(i =>
    {
        var date = Sunday4.AddDays(i);
        return new AttendanceReportViewDto
        {
            EmployeeId = employeeId,
            Date = date,
            ShiftType = ShiftType.Partido,
            ScheduledCheckIn = TimeSpan.FromHours(8),
            ScheduledCheckOut = TimeSpan.FromHours(13),
            ScheduledBlock2CheckIn = TimeSpan.FromHours(15),
            ScheduledBlock2CheckOut = TimeSpan.FromHours(19),
            ActualCheckIn = date.AddHours(8),
            ActualBlock1CheckOut = date.AddHours(13),
            ActualBlock2CheckIn = date.AddHours(15),
            MissingCheckOut = true,
            EarlyDepartureMinutes = 20,
            OvertimeMinutes = 60,
            TemporaryExits = new[]
            {
                new TemporaryExitDto(Guid.NewGuid(), date.AddHours(10), date.AddHours(10.5), 30, TemporaryExitStatus.ApprovedPaid, false),
                new TemporaryExitDto(Guid.NewGuid(), date.AddHours(16), date.AddHours(16.5), 30, TemporaryExitStatus.Pending, false)
            }
        };
    }).ToList();

    private static int PageCount(byte[] pdf) =>
        int.Parse(Regex.Match(Encoding.Latin1.GetString(pdf), @"/Count (\d+)").Groups[1].Value);

    [Theory]
    [InlineData(7, 1)]   // media hoja: dos tarjetas por hoja
    [InlineData(31, 2)]  // hoja completa: una tarjeta por hoja
    public void CardsPdf_CrowdedCards_KeepTheirSpace(int days, int expectedPages)
    {
        var data = new Dictionary<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>>
        {
            [("100", "Empleado Uno")] = CrowdedSplitDays("100", days),
            [("101", "Empleado Dos")] = CrowdedSplitDays("101", days)
        };

        var pdf = new ReportExportService().GenerateAttendanceCardsPdf(
            data, Sunday4, Sunday4.AddDays(days - 1), "Empresa", Placeholders.Image(200, 200));

        PageCount(pdf).Should().Be(expectedPages, "una tarjeta que no cabe se parte en otra hoja");
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 6)]
    public void PeriodExcel_FlexibleShift_ShowsFlexibleAsScheduledCheckIn(bool detailed, int scheduledInColumn)
    {
        var day1 = new AttendanceReportViewDto
        {
            EmployeeId = "200",
            EmployeeName = "Empleado Flex",
            Date = Sunday4,
            ShiftType = ShiftType.Flexible,
            ScheduledCheckIn = new TimeSpan(8, 25, 0),
            ScheduledCheckOut = new TimeSpan(16, 0, 0),
            ActualCheckIn = Sunday4.AddHours(8).AddMinutes(25),
            ActualCheckOut = Sunday4.AddHours(16).AddMinutes(25),
            TotalWorkedMinutes = 480
        };
        var day2 = day1 with
        {
            Date = Sunday4.AddDays(1),
            ScheduledCheckIn = new TimeSpan(9, 0, 0),
            ActualCheckIn = Sunday4.AddDays(1).AddHours(9),
            ActualCheckOut = Sunday4.AddDays(1).AddHours(17)
        };

        var bytes = new ReportExportService().GenerateExcel(
            new[] { day1, day2 }, Sunday4, Sunday4.AddDays(1), "Empresa", null, detailed);
        var sheet = Sheet(bytes);

        sheet.Cell(5, scheduledInColumn).GetString().Should().Be("Flexible");
    }

    [Fact]
    public void ExternalAttendanceLogsExcel_WritesHeadersAndSortedRows()
    {
        var logs = new[]
        {
            new ExternalAttendanceLogViewDto
            {
                Id = Guid.NewGuid(),
                BranchCode = "B01",
                BranchName = "Sucursal Norte",
                EmployeeId = "20",
                EmployeeName = "Maria Ruiz",
                CheckTime = new DateTime(2026, 12, 17, 9, 15, 0),
                VerifyMethod = "Huella",
                DeviceName = "Reloj Recepción",
                StatusId = 2,
                StatusName = "Transferido",
                RetryCount = 0
            },
            new ExternalAttendanceLogViewDto
            {
                Id = Guid.NewGuid(),
                BranchCode = "B01",
                BranchName = "Sucursal Norte",
                EmployeeId = "5",
                EmployeeName = "Luis Perez",
                CheckTime = new DateTime(2026, 12, 17, 8, 5, 0),
                VerifyMethod = "Tarjeta",
                DeviceName = "Reloj Recepción",
                StatusId = 3,
                StatusName = "Fallido",
                RetryCount = 2,
                ErrorMessage = "Sin conexión"
            }
        };

        var sheet = Sheet(new ReportExportService().GenerateExternalAttendanceLogsExcel(logs));

        sheet.Name.Should().Be("Logs Externos");
        sheet.Cell(1, 1).GetString().Should().Be("Sucursal");
        sheet.Cell(1, 9).GetString().Should().Be("Estado");
        sheet.Cell(2, 3).GetString().Should().Be("5");
        sheet.Cell(2, 9).GetString().Should().Be("Fallido");
        sheet.Cell(2, 11).GetString().Should().Be("Sin conexión");
        sheet.Cell(3, 3).GetString().Should().Be("20");
        sheet.Cell(3, 9).GetString().Should().Be("Transferido");
    }
}
