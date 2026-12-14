using System.Reflection;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Branches.Commands.CreateBranch;
using AttendanceSystem.Application.Features.Branches.Commands.UpdateBranch;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Application.Features.Departments.Commands.CreateDepartment;
using AttendanceSystem.Application.Features.Departments.Commands.DeleteDepartment;
using AttendanceSystem.Application.Features.Departments.Commands.UpdateDepartment;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Positions.Commands.CreatePosition;
using AttendanceSystem.Application.Features.Positions.Commands.DeletePosition;
using AttendanceSystem.Application.Features.Positions.Commands.UpdatePosition;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Features.Shifts.Commands.CreateShift;
using AttendanceSystem.Application.Features.Shifts.Commands.DeleteShift;
using AttendanceSystem.Application.Features.Shifts.Commands.UpdateShift;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class CatalogAndCalculatePagesCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public CatalogAndCalculatePagesCoverageTests()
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
    public async Task CalculateAttendance_CoversAllScopesValidationsCancelAndErrors()
    {
        var branchId = Guid.NewGuid();
        var emp = new EmployeeDto { Id = "101", FirstName = "Juan", LastName = "Perez", FullName = "Juan Perez", BranchId = branchId };
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new List<EmployeeDto> { emp }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { new() { Id = branchId, Name = "Matriz" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(new SystemConfigurationDto { WorkPeriodMode = WorkPeriodMode.Weekly }));

        var cut = RenderComponent<CalculateAttendance>();

        // Test Monthly and Fortnightly period calculations
        var cfgField = typeof(CalculateAttendance).GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cfgField.SetValue(cut.Instance, new SystemConfigurationDto { WorkPeriodMode = WorkPeriodMode.Monthly });
        InvokePrivate(cut.Instance, "CalculateCurrentPeriod");
        cfgField.SetValue(cut.Instance, new SystemConfigurationDto { WorkPeriodMode = WorkPeriodMode.Fortnightly, FortnightSecondDay = 16 });
        InvokePrivate(cut.Instance, "CalculateCurrentPeriod");

        // Branch & search
        InvokePrivate(cut.Instance, "OnBranchChanged", (Guid?)branchId);
        var s1 = await (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "", CancellationToken.None)!;
        s1.Should().HaveCount(1);
        var s2 = await (Task<IEnumerable<EmployeeDto>>)InvokePrivate(cut.Instance, "SearchEmployees", "Juan", CancellationToken.None)!;
        s2.Should().HaveCount(1);

        var scopeField = typeof(CalculateAttendance).GetField("CalculationScope", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var singleDateField = typeof(CalculateAttendance).GetField("SingleDate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var startField = typeof(CalculateAttendance).GetField("StartDate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var endField = typeof(CalculateAttendance).GetField("EndDate", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Scope = Day (null warning, then valid)
        scopeField.SetValue(cut.Instance, "Day");
        singleDateField.SetValue(cut.Instance, null);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));
        singleDateField.SetValue(cut.Instance, DateTime.Today);
        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(15);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));

        // Scope = Range (null warning, invalid range > max days, valid)
        scopeField.SetValue(cut.Instance, "Range");
        startField.SetValue(cut.Instance, null);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));
        startField.SetValue(cut.Instance, DateTime.Today.AddDays(-500));
        endField.SetValue(cut.Instance, DateTime.Today);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));
        startField.SetValue(cut.Instance, DateTime.Today.AddDays(-2));
        endField.SetValue(cut.Instance, DateTime.Today);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));

        // Scope = Period (null config error, then valid)
        scopeField.SetValue(cut.Instance, "Period");
        cfgField.SetValue(cut.Instance, null);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));
        cfgField.SetValue(cut.Instance, new SystemConfigurationDto { WorkPeriodMode = WorkPeriodMode.Fortnightly });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));

        // CancelCalculation & OperationCanceledException
        scopeField.SetValue(cut.Instance, "Day");
        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .Returns((ProcessDailyAttendanceCommand _, CancellationToken ct) =>
            {
                InvokePrivate(cut.Instance, "CancelCalculation");
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(0);
            });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));

        // Generic exception
        MediatorMock.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("calc fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "Calculate"));
    }

    [Fact]
    public async Task PositionsPage_CrudFilterImportAndExport_CoversAllBranches()
    {
        var pos = new PositionDto { Id = Guid.NewGuid(), Name = "Gerente", Description = "Líder", BaseSalary = 50000m, IsCritical = true };
        SenderMock.Setup(s => s.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new List<PositionDto> { pos }));

        var cut = RenderComponent<Positions>();

        var searchField = typeof(Positions).GetField("_searchString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        InvokePrivate(cut.Instance, "FilterFunc", pos).Should().Be(true);
        searchField.SetValue(cut.Instance, "Gerente");
        InvokePrivate(cut.Instance, "FilterFunc", pos).Should().Be(true);
        searchField.SetValue(cut.Instance, "Líder");
        InvokePrivate(cut.Instance, "FilterFunc", pos).Should().Be(true);
        searchField.SetValue(cut.Instance, "ZZZ");
        InvokePrivate(cut.Instance, "FilterFunc", pos).Should().Be(false);

        // Create
        var createCmd = new CreatePositionCommand("Analista", "Desc", 20000m, false);
        _dialogMock.Setup(d => d.ShowAsync<PositionDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Failure("dup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));

        // Edit
        var updateCmd = new UpdatePositionCommand(pos.Id, "Gerente Sr", "Desc", 55000m, true);
        _dialogMock.Setup(d => d.ShowAsync<PositionDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Success(MediatR.Unit.Value));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", pos));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", pos));

        // Delete
        _dialogMock.Setup(d => d.ShowAsync<ConfirmDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        SenderMock.Setup(s => s.Send(It.IsAny<DeletePositionCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeletePosition", pos));
        SenderMock.Setup(s => s.Send(It.IsAny<DeletePositionCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure("in use"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeletePosition", pos));

        // Import & Export
        _dialogMock.Setup(d => d.ShowAsync<ImportPositionsDialog>(It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ImportPositions"));

        ExportServiceMock.Setup(e => e.GeneratePositionsExcel(It.IsAny<IEnumerable<PositionDto>>())).Returns(new byte[] { 1, 2 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));
        ExportServiceMock.Setup(e => e.GeneratePositionsExcel(It.IsAny<IEnumerable<PositionDto>>())).Throws(new Exception("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        // Load error
        SenderMock.Setup(s => s.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Failure("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadPositions"));
    }

    [Fact]
    public async Task DepartmentsPage_CrudFilterImportAndExport_CoversAllBranches()
    {
        var dept = new DepartmentDto { Id = Guid.NewGuid(), Name = "TI", Description = "Sistemas" };
        SenderMock.Setup(s => s.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new List<DepartmentDto> { dept }));

        var cut = RenderComponent<Departments>();

        var searchField = typeof(Departments).GetField("_searchString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        InvokePrivate(cut.Instance, "FilterFunc", dept).Should().Be(true);
        searchField.SetValue(cut.Instance, "TI");
        InvokePrivate(cut.Instance, "FilterFunc", dept).Should().Be(true);
        searchField.SetValue(cut.Instance, "Sistemas");
        InvokePrivate(cut.Instance, "FilterFunc", dept).Should().Be(true);
        searchField.SetValue(cut.Instance, "ZZZ");
        InvokePrivate(cut.Instance, "FilterFunc", dept).Should().Be(false);

        // Create
        var createCmd = new CreateDepartmentCommand("RH", "Personal");
        _dialogMock.Setup(d => d.ShowAsync<DepartmentDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Failure("dup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));

        // Edit
        var updateCmd = new UpdateDepartmentCommand(dept.Id, "TI Corp", "Desc");
        _dialogMock.Setup(d => d.ShowAsync<DepartmentDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Success(MediatR.Unit.Value));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", dept));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", dept));

        // Delete
        _dialogMock.Setup(d => d.ShowAsync<ConfirmDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteDepartmentCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteDepartment", dept));
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteDepartmentCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure("in use"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteDepartment", dept));

        // Import & Export
        _dialogMock.Setup(d => d.ShowAsync<ImportDepartmentsDialog>(It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ImportDepartments"));

        ExportServiceMock.Setup(e => e.GenerateDepartmentsExcel(It.IsAny<IEnumerable<DepartmentDto>>())).Returns(new byte[] { 1, 2 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));
        ExportServiceMock.Setup(e => e.GenerateDepartmentsExcel(It.IsAny<IEnumerable<DepartmentDto>>())).Throws(new Exception("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        // Load error
        SenderMock.Setup(s => s.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Failure("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadDepartments"));
    }

    [Fact]
    public async Task ShiftsPage_CrudFilterAndEffectiveDate_CoversAllBranches()
    {
        var shift = new ShiftDto { Id = Guid.NewGuid(), Name = "Matutino", StartTime = new TimeSpan(8, 0, 0), EndTime = new TimeSpan(17, 0, 0), WorkHours = new TimeSpan(8, 0, 0), ShiftType = ShiftType.Matutino };
        SenderMock.Setup(s => s.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new List<ShiftDto> { shift }));

        var cut = RenderComponent<Shifts>();

        var searchField = typeof(Shifts).GetField("_searchString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        InvokePrivate(cut.Instance, "FilterFunc", shift).Should().Be(true);
        searchField.SetValue(cut.Instance, "Matutino");
        InvokePrivate(cut.Instance, "FilterFunc", shift).Should().Be(true);
        searchField.SetValue(cut.Instance, "Nocturno");
        InvokePrivate(cut.Instance, "FilterFunc", shift).Should().Be(false);

        // Create
        var createCmd = new CreateShiftCommand("Vespertino", new TimeSpan(14, 0, 0), 10, new TimeSpan(8, 0, 0), ShiftType.Vespertino, null);
        _dialogMock.Setup(d => d.ShowAsync<ShiftDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Failure("dup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));

        // Edit (EffectiveDateDialog cancel, then ok -> success & failure)
        var updateCmd = new UpdateShiftCommand(shift.Id, "Matutino 2", new TimeSpan(8, 0, 0), 10, new TimeSpan(8, 0, 0), ShiftType.Matutino, null);
        _dialogMock.Setup(d => d.ShowAsync<ShiftDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        _dialogMock.Setup(d => d.ShowAsync<EffectiveDateDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Cancel()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", shift));

        _dialogMock.Setup(d => d.ShowAsync<EffectiveDateDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(DateTime.Today)));
        SenderMock.Setup(s => s.Send(It.IsAny<UpdateShiftCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", shift));
        SenderMock.Setup(s => s.Send(It.IsAny<UpdateShiftCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", shift));

        // Delete
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteShiftCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteShift", shift));
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteShiftCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure("in use"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteShift", shift));

        // Load error
        SenderMock.Setup(s => s.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Failure("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadShifts"));
    }

    [Fact]
    public async Task BranchesPage_CrudFilterImportAndExport_CoversAllBranches()
    {
        var branch = new BranchDto { Id = Guid.NewGuid(), Code = "M01", Name = "Matriz", Address = "Av Central 100" };
        SenderMock.Setup(s => s.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { branch }));

        var cut = RenderComponent<Branches>();

        var searchField = typeof(Branches).GetField("_searchString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        InvokePrivate(cut.Instance, "FilterFunc", branch).Should().Be(true);
        searchField.SetValue(cut.Instance, "M01");
        InvokePrivate(cut.Instance, "FilterFunc", branch).Should().Be(true);
        searchField.SetValue(cut.Instance, "Matriz");
        InvokePrivate(cut.Instance, "FilterFunc", branch).Should().Be(true);
        searchField.SetValue(cut.Instance, "Central");
        InvokePrivate(cut.Instance, "FilterFunc", branch).Should().Be(true);
        searchField.SetValue(cut.Instance, "ZZZ");
        InvokePrivate(cut.Instance, "FilterFunc", branch).Should().Be(false);

        // Create
        var createCmd = new CreateBranchCommand("N01", "Norte", "Calle 1", false, null);
        _dialogMock.Setup(d => d.ShowAsync<BranchDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<Guid>.Failure("dup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));

        // Edit
        var updateCmd = new UpdateBranchCommand(branch.Id, "M01", "Matriz 2", "Av 2", false, null);
        _dialogMock.Setup(d => d.ShowAsync<BranchDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Success(MediatR.Unit.Value));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", branch));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<MediatR.Unit>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", branch));

        // Import & Export
        _dialogMock.Setup(d => d.ShowAsync<ImportBranchesDialog>(It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ImportBranches"));

        ExportServiceMock.Setup(e => e.GenerateBranchesExcel(It.IsAny<IEnumerable<BranchDto>>())).Returns(new byte[] { 1, 2 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));
        ExportServiceMock.Setup(e => e.GenerateBranchesExcel(It.IsAny<IEnumerable<BranchDto>>())).Throws(new Exception("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        // Load error
        SenderMock.Setup(s => s.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Failure("db err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadBranches"));
    }
}
