using System.Reflection;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.DTOs.Import;
using AttendanceSystem.Application.Features.Attendance.Commands.DownloadFromAllDevices;
using AttendanceSystem.Application.Features.Attendance.Commands.DownloadFromDevice;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Attendance.Commands.RegisterManualAttendance;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Application.Features.Devices.Queries.GetActiveDevices;
using AttendanceSystem.Application.Features.DownloadLogs.Queries.GetDownloadLogs;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Reports;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class CardsDownloadManualCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public CardsDownloadManualCoverageTests()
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
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return method.Invoke(instance, args);
    }

    [Fact]
    public async Task AttendanceCards_PeriodsFiltersLoadDataPrintAndExportPdf_CoversAllBranches()
    {
        var branchId = Guid.NewGuid();
        var emp = new EmployeeDto { Id = "101", FirstName = "Juan", LastName = "Perez", FullName = "Juan Perez", BranchId = branchId };
        var config = new SystemConfigurationDto
        {
            CompanyName = "Acme",
            CompanyLogo = new byte[] { 1, 2, 3 },
            WorkPeriodMode = WorkPeriodMode.Fortnightly
        };
        var today = DateTime.Today;
        var rows = new List<AttendanceReportViewDto>
        {
            new()
            {
                EmployeeId = "101",
                EmployeeName = "Juan Perez",
                Date = today,
                ShiftType = ShiftType.Matutino,
                ScheduledCheckIn = new TimeSpan(8, 0, 0),
                ScheduledCheckOut = new TimeSpan(17, 0, 0),
                ActualCheckIn = today.AddHours(8),
                ActualCheckOut = today.AddHours(17),
                OvertimeMinutes = 90
            },
            new()
            {
                EmployeeId = "ABC",
                EmployeeName = "Maria Split",
                Date = today,
                ShiftType = ShiftType.Partido,
                ScheduledCheckIn = new TimeSpan(8, 0, 0),
                ScheduledCheckOut = new TimeSpan(12, 0, 0),
                ScheduledBlock2CheckIn = new TimeSpan(14, 0, 0),
                ScheduledBlock2CheckOut = new TimeSpan(18, 0, 0),
                MissingCheckIn = true,
                MissingCheckOut = true,
                OvertimeMinutes = 0
            }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(config));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new List<EmployeeDto> { emp }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { new() { Id = branchId, Name = "Matriz" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

        var cut = RenderComponent<AttendanceCards>();

        // Period selection modes
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnDateSelectionModeChanged", "Period"));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnPeriodModeChanged", WorkPeriodMode.Weekly));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnPeriodModeChanged", WorkPeriodMode.Monthly));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnYearChanged", 2026));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnPeriodChanged", new object?[] { null }));
        // LoadData with null dates warning
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
        // Restore period
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnDateSelectionModeChanged", "Period"));

        // Branch & SearchEmployees & ToggleObservation
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "OnBranchChanged", (Guid?)branchId));
        var s1 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "", CancellationToken.None)!);
        s1.Should().HaveCount(1);
        var s2 = await cut.InvokeAsync(() => (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "Juan", CancellationToken.None)!);
        s2.Should().HaveCount(1);
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ToggleObservation", CardObservationKinds.Absence, false));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ToggleObservation", CardObservationKinds.Absence, true));

        // LoadData: All
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
        cut.Render();
        cut.Markup.Should().Contain("Juan Perez");
        cut.Markup.Should().Contain("Maria Split");

        // ExportPdf & Print (success + exception)
        ExportServiceMock.Setup(e => e.GenerateAttendanceCardsPdf(
                It.IsAny<Dictionary<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>>>(),
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>(), It.IsAny<bool>(), It.IsAny<CardObservationKinds>()))
            .Returns(new byte[] { 1, 2, 3 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportPdf"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Print"));

        ExportServiceMock.Setup(e => e.GenerateAttendanceCardsPdf(
                It.IsAny<Dictionary<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>>>(),
                It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>(), It.IsAny<byte[]?>(), It.IsAny<bool>(), It.IsAny<CardObservationKinds>()))
            .Throws(new Exception("pdf fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportPdf"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Print"));

        // FilterType = Specific (null employee warning, then with employee)
        var filterField = typeof(AttendanceCards).GetField("FilterType", BindingFlags.Instance | BindingFlags.NonPublic)!;
        filterField.SetValue(cut.Instance, "Specific");
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
        typeof(AttendanceCards).GetField("SelectedEmployeeObj", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, emp);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));

        // FilterType = Range (missing bounds warning, then with bounds)
        filterField.SetValue(cut.Instance, "Range");
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
        typeof(AttendanceCards).GetField("StartEmployeeId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, 100);
        typeof(AttendanceCards).GetField("EndEmployeeId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, 200);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));

        // Empty result & exception
        filterField.SetValue(cut.Instance, "All");
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceReportViewDto>());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("query err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadData"));
    }

    [Fact]
    public async Task DownloadPage_DownloadsLogsAdmsEventsAndDetails_CoversAllBranches()
    {
        var sdkDevId = Guid.NewGuid().ToString();
        var admsDevId = Guid.NewGuid().ToString();
        var devices = new List<DeviceDto>
        {
            new() { DeviceId = sdkDevId, Name = "Reloj SDK", SerialNumber = "SN-SDK", DownloadMethod = DeviceDownloadMethod.Sdk, IsActive = true },
            new() { DeviceId = admsDevId, Name = "Reloj ADMS", SerialNumber = "SN-ADMS", DownloadMethod = DeviceDownloadMethod.Adms, IsActive = true }
        };
        var log = DownloadLog.Create(DeviceId.From(sdkDevId), DownloadType.Manual, "u1", "admin");

        MediatorMock.Setup(m => m.Send(It.IsAny<GetActiveDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(devices));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDownloadLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadLog>>.Success(new List<DownloadLog> { log }));

        var cut = RenderComponent<Download>();
        cut.Markup.Should().Contain("Reloj SDK");

        // HandleAdmsDownloadStatusChanged (success + failure)
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "HandleAdmsDownloadStatusChanged", "SN-ADMS", Guid.NewGuid(), true, 10, 4, null));
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "HandleAdmsDownloadStatusChanged", "SN-ADMS", Guid.NewGuid(), false, 0, 0, "Timeout"));

        // DownloadFromAllDevices (success, failure, forceFullSync cancel & confirm)
        MediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromAllDevicesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadResultDto>>.Success(Array.Empty<DownloadResultDto>()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromAllDevices"));

        MediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromAllDevicesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadResultDto>>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromAllDevices"));

        var forceField = typeof(Download).GetField("_forceFullSync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        forceField.SetValue(cut.Instance, true);
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(false);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromAllDevices"));
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromAllDevices"));
        forceField.SetValue(cut.Instance, false);

        // DownloadFromDevice: SDK with quarantine warnings, ADMS, failure, forceFullSync cancel
        MediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DownloadResultDto>.Success(new DownloadResultDto(
                sdkDevId, 10, DateTime.UtcNow, null, null, true, null, null,
                default, false, "Desfase de reloj", 2, 1, null)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromDevice", sdkDevId));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromDevice", admsDevId));

        MediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DownloadResultDto>.Failure("conn err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromDevice", sdkDevId));

        forceField.SetValue(cut.Instance, true);
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(false);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadFromDevice", sdkDevId));
        forceField.SetValue(cut.Instance, false);

        // FilterLogs, ClearFilter, ShowDetails, LoadLogs error & exception
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "FilterLogs"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ClearFilter"));

        _dialogMock.Setup(d => d.ShowAsync<DownloadLogDetailsDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ShowDetails", log));

        MediatorMock.Setup(m => m.Send(It.IsAny<GetDownloadLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadLog>>.Failure("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadLogs", false));

        MediatorMock.Setup(m => m.Send(It.IsAny<GetDownloadLogsQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("boom"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadLogs", false));

        await cut.Instance.DisposeAsync();
    }

    [Fact]
    public async Task ManualLogsPage_BulkAssignmentTemplateAndImportUpload_CoversAllBranches()
    {
        var branchId = Guid.NewGuid();
        var emps = new List<EmployeeDto>
        {
            new() { Id = "101", FirstName = "Juan", LastName = "Perez", FullName = "Juan Perez", BranchId = branchId, Status = EmployeeStatus.Alta },
            new() { Id = "102", FirstName = "Ana", LastName = "Lopez", FullName = "Ana Lopez", BranchId = branchId, Status = EmployeeStatus.Alta }
        };
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { new() { Id = branchId, Name = "Matriz" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(emps));

        var cut = RenderComponent<ManualLogs>();

        // GetMultiSelectionText
        InvokePrivate(cut.Instance, "GetMultiSelectionText", new List<string>()).Should().Be("Seleccione empleados");
        InvokePrivate(cut.Instance, "GetMultiSelectionText", new List<string> { "101", "102" }).Should().Be("Todos los empleados seleccionados");
        InvokePrivate(cut.Instance, "GetMultiSelectionText", new List<string> { "101" }).Should().Be("1 empleados seleccionados");

        // ProcessBulkAssignment validation branches
        var dateRangeField = typeof(ManualLogs).GetField("_dateRange", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var timeField = typeof(ManualLogs).GetField("_time", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var empIdsField = typeof(ManualLogs).GetField("_selectedEmployeeIds", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var reasonField = typeof(ManualLogs).GetField("_bulkReason", BindingFlags.Instance | BindingFlags.NonPublic)!;

        dateRangeField.SetValue(cut.Instance, new DateRange(null, null));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        dateRangeField.SetValue(cut.Instance, new DateRange(DateTime.Today, DateTime.Today));
        timeField.SetValue(cut.Instance, null);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        timeField.SetValue(cut.Instance, new TimeSpan(8, 0, 0));
        empIdsField.SetValue(cut.Instance, new HashSet<string>());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        empIdsField.SetValue(cut.Instance, new HashSet<string> { "101", "102" });
        reasonField.SetValue(cut.Instance, "");
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        // ProcessBulkAssignment: all success
        reasonField.SetValue(cut.Instance, "Falla eléctrica");
        MediatorMock.Setup(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        // ProcessBulkAssignment: mix of failure & exception
        MediatorMock.Setup(m => m.Send(It.Is<RegisterManualAttendanceCommand>(c => c.EmployeeId == "101"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("dup"));
        MediatorMock.Setup(m => m.Send(It.Is<RegisterManualAttendanceCommand>(c => c.EmployeeId == "102"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ProcessBulkAssignment"));

        // DownloadTemplate: success & exception
        ImportServiceMock.Setup(i => i.GenerateAttendanceLogsTemplate()).Returns(new byte[] { 1, 2, 3 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadTemplate"));
        ImportServiceMock.Setup(i => i.GenerateAttendanceLogsTemplate()).Throws(new Exception("tpl err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DownloadTemplate"));

        // UploadFiles: null, empty reason, parse errors only, valid + error entries, exception
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadFiles", new object?[] { null }));

        var fileMock = new Mock<IBrowserFile>();
        fileMock.Setup(f => f.Name).Returns("logs.xlsx");
        fileMock.Setup(f => f.OpenReadStream(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(() => new MemoryStream(Encoding.UTF8.GetBytes("xlsx")));

        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadFiles", fileMock.Object)); // empty _importReason

        typeof(ManualLogs).GetField("_importReason", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, "Importación inicial");

        ImportServiceMock.Setup(i => i.ParseAttendanceLogsAsync(It.IsAny<Stream>(), It.IsAny<string>()))
            .ReturnsAsync(new ImportResult<ImportedLogEntryDto> { Errors = new List<string> { "Fila 2 inválida" } });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadFiles", fileMock.Object));

        var validEntries = new List<ImportedLogEntryDto>
        {
            new("101", DateTime.Today.AddHours(8)),
            new("101", DateTime.Today.AddDays(1).AddHours(8)),
            new("102", DateTime.Today.AddHours(9))
        };
        ImportServiceMock.Setup(i => i.ParseAttendanceLogsAsync(It.IsAny<Stream>(), It.IsAny<string>()))
            .ReturnsAsync(new ImportResult<ImportedLogEntryDto> { ValidEntries = validEntries, Errors = new List<string> { "Aviso" } });
        MediatorMock.Setup(m => m.Send(It.Is<RegisterManualAttendanceCommand>(c => c.EmployeeId == "101"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.Is<RegisterManualAttendanceCommand>(c => c.EmployeeId == "102"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("not found"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadFiles", fileMock.Object));

        ImportServiceMock.Setup(i => i.ParseAttendanceLogsAsync(It.IsAny<Stream>(), It.IsAny<string>()))
            .ThrowsAsync(new Exception("corrupt file"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadFiles", fileMock.Object));
    }
}
