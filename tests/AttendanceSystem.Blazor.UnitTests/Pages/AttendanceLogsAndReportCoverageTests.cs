using System.Reflection;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.ManuallyAssignAttendance;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Attendance.Commands.RegisterManualAttendance;
using AttendanceSystem.Application.Features.Attendance.Commands.UpdateDailyShift;
using AttendanceSystem.Application.Features.Attendance.Decisions;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceLogs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class AttendanceLogsAndReportCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public AttendanceLogsAndReportCoverageTests()
    {
        Services.AddSingleton(_dialogMock.Object);
    }

    private static IDialogReference MockDialogRef(DialogResult result)
    {
        var r = new Mock<IDialogReference>();
        r.Setup(x => x.Result).Returns(Task.FromResult<DialogResult?>(result));
        return r.Object;
    }

    private static Task InvokePrivateAsync(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return (Task)method.Invoke(instance, args)!;
    }

    private static object? InvokePrivate(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Static)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return method.Invoke(method.IsStatic ? null : instance, args);
    }

    [Fact]
    public async Task AttendanceLogs_CoversManualLogsShiftChangesAssignmentsTempExitsAndExport()
    {
        var emp = new EmployeeDto { Id = "101", FirstName = "Juan", LastName = "Perez", FullName = "Juan Perez" };
        var today = DateTime.Today;
        var logs = new List<AttendanceLogViewDto>
        {
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(8), VerifyMethod = "Huella", EntryType = "Entrada", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(13), VerifyMethod = "Huella", EntryType = "Salida Temp", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExit = true, TemporaryExitStatus = TemporaryExitStatus.Lunch, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(14), VerifyMethod = "Huella", EntryType = "Regreso", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExitReturn = true, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(15), VerifyMethod = "Huella", EntryType = "Salida Temp", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExit = true, TemporaryExitStatus = TemporaryExitStatus.ApprovedPaid, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(15.5), VerifyMethod = "Huella", EntryType = "Salida Temp", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExit = true, TemporaryExitStatus = TemporaryExitStatus.ApprovedUnpaid, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(16), VerifyMethod = "Huella", EntryType = "Salida Temp", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExit = true, TemporaryExitStatus = TemporaryExitStatus.Dismissed, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(16.5), VerifyMethod = "Huella", EntryType = "Salida Temp", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, IsTemporaryExit = true, TemporaryExitStatus = TemporaryExitStatus.Pending, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(17), VerifyMethod = "Huella", EntryType = "Salida", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, DayRevision = 1 },
            new() { Id = Guid.NewGuid(), EmployeeId = "101", EmployeeName = "Juan Perez", CheckTime = today.AddHours(18), VerifyMethod = "Huella", EntryType = "Otro", DeviceName = "Reloj 1", Status = "OK", AssignedDate = today, DayRevision = 1 }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new List<EmployeeDto> { emp }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(logs);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDayAdjustmentStateQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DayAdjustmentStateDto("Matutino", true, 2, 1));

        var cut = Render<AttendanceLogs>();
        cut.Markup.Should().Contain("Juan Perez");

        // SearchEmployees (empty & matching)
        var search1 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "", CancellationToken.None)!);
        search1.Should().HaveCount(1);
        var search2 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "Juan", CancellationToken.None)!);
        search2.Should().HaveCount(1);

        // Select employee & reload
        typeof(AttendanceLogs).GetField("SelectedEmployeeObj", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, emp);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));

        // OpenManualLogDialog -> CreateManualLog (success + recalc success, recalc throws, failure, exception)
        _dialogMock.Setup(d => d.ShowAsync<ManualLogDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new ManualLogDialog.ManualLogResult(today.AddHours(8), "Olvido"))));
        MediatorMock.Setup(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenManualLogDialog"));

        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("recalc err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenManualLogDialog"));

        MediatorMock.Setup(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("dup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenManualLogDialog"));

        MediatorMock.Setup(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("manual crash"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenManualLogDialog"));

        // OpenChangeShiftDialog (get shifts fail, success, update fail)
        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Failure("no shifts"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenChangeShiftDialog"));

        var shiftId = Guid.NewGuid();
        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new List<ShiftDto> { new() { Id = shiftId, Name = "Matutino" } }));
        _dialogMock.Setup(d => d.ShowAsync<ChangeShiftDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(shiftId)));
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateDailyShiftCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenChangeShiftDialog"));

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateDailyShiftCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("shift fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenChangeShiftDialog"));

        // ClassifyTemporaryExit (all statuses + null + ReasonDialog ok/cancel)
        _dialogMock.Setup(d => d.ShowAsync<ReasonDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok("Motivo válido")));
        MediatorMock.Setup(m => m.Send(It.IsAny<ClassifyTemporaryExitCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, true, null)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", logs[1], (TemporaryExitStatus?)TemporaryExitStatus.Lunch));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", logs[1], (TemporaryExitStatus?)TemporaryExitStatus.ApprovedPaid));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", logs[1], (TemporaryExitStatus?)TemporaryExitStatus.ApprovedUnpaid));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", logs[1], (TemporaryExitStatus?)TemporaryExitStatus.Dismissed));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", logs[1], (TemporaryExitStatus?)null));

        // AssignLog (Entrada, None, Restaurar + concurrency conflict + generic error)
        MediatorMock.Setup(m => m.Send(It.IsAny<ManuallyAssignAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, false, "Pendiente")));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "AssignLog", logs[0], "Entrada"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "AssignLog", logs[0], "None"));

        MediatorMock.Setup(m => m.Send(It.IsAny<ManuallyAssignAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Failure("El día cambió mientras se editaba"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "AssignLog", logs[0], "Restaurar"));

        MediatorMock.Setup(m => m.Send(It.IsAny<ManuallyAssignAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Failure("Otro error"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "AssignLog", logs[0], "Restaurar"));

        // ClearShiftOverride, ClearRestDayOverride, OpenHistory, OpenHistoryForRecord
        MediatorMock.Setup(m => m.Send(It.IsAny<ClearDailyShiftOverrideCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, true, null)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClearShiftOverride"));

        MediatorMock.Setup(m => m.Send(It.IsAny<ClearDailyRestDayOverrideCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, true, null)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClearRestDayOverride"));

        _dialogMock.Setup(d => d.ShowAsync<AttendanceHistoryDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenHistory"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenHistoryForRecord", logs[0]));

        // ExportToExcel (success + exception)
        ExportServiceMock.Setup(e => e.GenerateAttendanceLogsExcel(It.IsAny<IEnumerable<AttendanceLogViewDto>>()))
            .Returns(new byte[] { 1, 2, 3 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        ExportServiceMock.Setup(e => e.GenerateAttendanceLogsExcel(It.IsAny<IEnumerable<AttendanceLogViewDto>>()))
            .Throws(new Exception("Excel fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));
    }

    [Fact]
    public async Task AttendanceReport_CoversOvertimeTempExitsBranchFilterAndAllExports()
    {
        var branchId = Guid.NewGuid();
        var emp = new EmployeeDto { Id = "101", FirstName = "Juan", LastName = "Perez", FullName = "Juan Perez", BranchId = branchId };
        var today = DateTime.Today;

        var reportRows = new List<AttendanceReportViewDto>
        {
            new()
            {
                EmployeeId = "101",
                EmployeeName = "Juan Perez",
                Date = today,
                RawOvertimeMinutes = 90,
                AdjustmentRevision = 2,
                TemporaryExits = new List<TemporaryExitDto>
                {
                    new(Guid.NewGuid(), today.AddHours(13), today.AddHours(14), 60, TemporaryExitStatus.Pending, false),
                    new(Guid.NewGuid(), today.AddHours(15), today.AddHours(15.5), 30, TemporaryExitStatus.Lunch, true),
                    new(Guid.NewGuid(), today.AddHours(16), today.AddHours(16.2), 12, TemporaryExitStatus.ApprovedPaid, false),
                    new(Guid.NewGuid(), today.AddHours(16.5), today.AddHours(16.7), 12, TemporaryExitStatus.ApprovedUnpaid, false),
                    new(Guid.NewGuid(), today.AddHours(17), today.AddHours(17.1), 6, TemporaryExitStatus.Dismissed, false)
                }
            },
            new()
            {
                EmployeeId = "ABC",
                EmployeeName = "Maria Lopez",
                Date = today,
                RawOvertimeMinutes = 60,
                OvertimeMinutes = 60,
                AdjustmentRevision = 1
            }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new List<EmployeeDto> { emp }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { new() { Id = branchId, Name = "Matriz" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reportRows);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetClosedPeriodsInRangeQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new AttendancePeriod(today.AddDays(-15), today) });

        var cut = Render<AttendanceReport>();
        cut.Markup.Should().Contain("Juan Perez");
        cut.Markup.Should().Contain("Maria Lopez");

        // OnBranchChanged & SearchEmployees
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnBranchChanged", (Guid?)branchId));
        var s1 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "", CancellationToken.None)!);
        s1.Should().HaveCount(1);
        var s2 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "Juan", CancellationToken.None)!);
        s2.Should().HaveCount(1);

        // SetDayOvertime (authorize, revoke, conflict, error)
        MediatorMock.Setup(m => m.Send(It.IsAny<SetDailyOvertimeAuthorizationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, true, null)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SetDayOvertime", reportRows[0], true, (int?)60));

        MediatorMock.Setup(m => m.Send(It.IsAny<SetDailyOvertimeAuthorizationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Failure("Modificado mientras se editaba"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SetDayOvertime", reportRows[1], false, (int?)null));

        MediatorMock.Setup(m => m.Send(It.IsAny<SetDailyOvertimeAuthorizationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Failure("Error generico"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SetDayOvertime", reportRows[1], false, (int?)null));

        // ClassifyTemporaryExit
        _dialogMock.Setup(d => d.ShowAsync<ReasonDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok("Cita médica")));
        MediatorMock.Setup(m => m.Send(It.IsAny<ClassifyTemporaryExitCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(2, false, "Guardado")));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", reportRows[0], reportRows[0].TemporaryExits[0], (TemporaryExitStatus?)TemporaryExitStatus.ApprovedPaid));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClassifyTemporaryExit", reportRows[0], reportRows[0].TemporaryExits[0], (TemporaryExitStatus?)null));

        // SortByEmployeeId
        InvokePrivate(cut.Instance, "SortByEmployeeId", reportRows[0]).Should().Be(101L);
        InvokePrivate(cut.Instance, "SortByEmployeeId", reportRows[1]).Should().Be("ABC");

        // Exports (success + exception)
        ExportServiceMock.Setup(e => e.GenerateExcel(It.IsAny<IEnumerable<AttendanceReportViewDto>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>(), It.IsAny<bool>()))
            .Returns(new byte[] { 1, 2 });
        ExportServiceMock.Setup(e => e.GeneratePdf(It.IsAny<IEnumerable<AttendanceReportViewDto>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>()))
            .Returns(new byte[] { 1, 2 });
        ExportServiceMock.Setup(e => e.GenerateContpaqiNominaExport(It.IsAny<IEnumerable<AttendanceReportViewDto>>()))
            .Returns(new byte[] { 1, 2 });
        ExportServiceMock.Setup(e => e.GenerateAspelNoiExport(It.IsAny<IEnumerable<AttendanceReportViewDto>>()))
            .Returns(new byte[] { 1, 2 });

        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportExcel", true));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportExcel", false));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportPdf"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportContpaqi"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportAspelNoi"));

        ExportServiceMock.Setup(e => e.GenerateExcel(It.IsAny<IEnumerable<AttendanceReportViewDto>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>(), It.IsAny<bool>()))
            .Throws(new Exception("xls err"));
        ExportServiceMock.Setup(e => e.GeneratePdf(It.IsAny<IEnumerable<AttendanceReportViewDto>>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>()))
            .Throws(new Exception("pdf err"));
        ExportServiceMock.Setup(e => e.GenerateContpaqiNominaExport(It.IsAny<IEnumerable<AttendanceReportViewDto>>()))
            .Throws(new Exception("contpaqi err"));
        ExportServiceMock.Setup(e => e.GenerateAspelNoiExport(It.IsAny<IEnumerable<AttendanceReportViewDto>>()))
            .Throws(new Exception("noi err"));

        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportExcel", true));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportPdf"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportContpaqi"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportAspelNoi"));

        // Empty list warnings
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceReportViewDto>());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportExcel", true));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportPdf"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportContpaqi"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportAspelNoi"));
    }
}
