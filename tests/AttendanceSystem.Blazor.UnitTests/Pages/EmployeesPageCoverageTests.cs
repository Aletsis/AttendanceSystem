using System.Reflection;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.ExternalEmployees;
using AttendanceSystem.Application.Features.ExternalEmployees.Commands;
using AttendanceSystem.Application.Features.ExternalEmployees.Queries;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Features.Roster.Commands.GenerateRotationPattern;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class EmployeesPageCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public EmployeesPageCoverageTests()
    {
        Services.AddSingleton(_dialogMock.Object);
    }

    private static IDialogReference MockDialogRef(DialogResult result)
    {
        var r = new Mock<IDialogReference>();
        r.Setup(x => x.Result).Returns(Task.FromResult<DialogResult?>(result));
        return r.Object;
    }

    private static EmployeeDto MakeEmployee(string id = "101", Guid? branchId = null) => new()
    {
        Id = id,
        FirstName = "Juan",
        LastName = "Perez",
        FullName = "Juan Perez",
        Email = "juan@test.com",
        PhoneNumber = "5551234",
        HireDate = new DateTime(2024, 1, 1),
        BranchId = branchId ?? Guid.NewGuid(),
        BranchName = "Sucursal Matriz",
        DepartmentId = Guid.NewGuid(),
        DepartmentName = "TI",
        PositionId = Guid.NewGuid(),
        PositionName = "Dev",
        Status = EmployeeStatus.Alta,
        ShiftType = ShiftType.Matutino,
        Gender = Gender.Male
    };

    private static ExternalEmployeeDto MakeExternalEmployee(Guid branchId) => new()
    {
        Id = Guid.NewGuid(),
        BranchId = branchId,
        BranchCode = "E01",
        BranchName = "Sucursal Externa",
        EmployeeNumber = "2001",
        FirstName = "Ana",
        LastName = "Lopez",
        FullName = "Ana Lopez",
        Department = "TI",
        Position = "Dev",
        PhoneNumber = "5559999",
        CardNumber = "999",
        FingerprintCount = 2,
        Status = EmployeeStatus.Alta
    };

    private void SetupBaseCatalogs(Guid internalBranchId, Guid externalBranchId, EmployeeDto emp, ExternalEmployeeDto extEmp)
    {
        SenderMock.Setup(s => s.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto>
            {
                new() { Id = internalBranchId, Name = "Sucursal Matriz", Code = "M01", IsExternal = false },
                new() { Id = externalBranchId, Name = "Sucursal Externa", Code = "E01", IsExternal = true }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new List<DepartmentDto>
            {
                new() { Id = Guid.NewGuid(), Name = "TI" }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new List<PositionDto>
            {
                new() { Id = Guid.NewGuid(), Name = "Dev" }
            }));
        SenderMock.Setup(s => s.Send(It.IsAny<GetEmployeesWithPaginationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PaginatedEmployeesDto>.Success(new PaginatedEmployeesDto(new List<EmployeeDto> { emp }, 1)));
        SenderMock.Setup(s => s.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Success(new List<ExternalEmployeeDto> { extEmp }));
    }

    private static Task InvokePrivateAsync(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return (Task)method.Invoke(instance, args)!;
    }

    [Fact]
    public async Task Employees_InternalCrudExportImportAndDialogs_CoversAllBranches()
    {
        var intBranchId = Guid.NewGuid();
        var extBranchId = Guid.NewGuid();
        var emp = MakeEmployee("101", intBranchId);
        var extEmp = MakeExternalEmployee(extBranchId);
        SetupBaseCatalogs(intBranchId, extBranchId, emp, extEmp);

        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/employees?buscar=Juan");
        var cut = RenderComponent<Employees>();
        cut.Markup.Should().Contain("Juan Perez");

        // Search
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OnSearch", "Perez"));

        // 1. Create via EmployeeDialogResult (with rotation success, rotation error, without rotation, and create failure)
        var createCmd = new CreateEmployeeCommand(
            "102", "Luis", "Gomez", "l@t.com", "555", DateTime.Today,
            Gender.Male, intBranchId.ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            ShiftType.Matutino, null, 0, false,
            OvertimeCalculationMethod.NoRounding, OvertimeCapType.None, null, false);
        var rotCmd = new GenerateRotationPatternCommand(new List<string> { "102" }, DateTime.Today);

        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(emp));
        SenderMock.Setup(s => s.Send(rotCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(30);

        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { CreateCommand = createCmd, RotationPatternCommand = rotCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        // Rotation throws
        SenderMock.Setup(s => s.Send(rotCmd, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("Rot err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { "102" }));

        // Without rotation
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { CreateCommand = createCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        // Create failure
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Failure("dup id"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        // Direct CreateEmployeeCommand (success + failure)
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Success(emp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Failure("fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        // 2. Edit via EmployeeDialogResult (with rotation success, rotation error, without rotation, failure) + direct UpdateEmployeeCommand
        var updateCmd = new UpdateEmployeeCommand(
            "101", "Juan", "Perez", "j@t.com", "555", DateTime.Today,
            Gender.Male, EmployeeStatus.Alta, intBranchId.ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            ShiftType.Matutino, null, 0, false,
            OvertimeCalculationMethod.NoRounding, OvertimeCapType.None, null, false);

        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Success(emp));
        SenderMock.Setup(s => s.Send(rotCmd, It.IsAny<CancellationToken>())).ReturnsAsync(30);
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { UpdateCommand = updateCmd, RotationPatternCommand = rotCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        SenderMock.Setup(s => s.Send(rotCmd, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("Rot fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { UpdateCommand = updateCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        // Direct UpdateEmployeeCommand
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Success(emp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>())).ReturnsAsync(Result<EmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        // 3. Details, Delete, Import, Export, SendInternalToDevice
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDetailsDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenDetailsDialog", emp));

        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteEmployeeCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteEmployee", "101"));
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteEmployeeCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result.Failure("in use"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteEmployee", "101"));

        _dialogMock.Setup(d => d.ShowAsync<ImportEmployeesDialog>(It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ImportEmployees"));

        ExportServiceMock.Setup(e => e.GenerateEmployeesExcel(It.IsAny<IEnumerable<EmployeeDto>>()))
            .Returns(new byte[] { 1, 2, 3 });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        ExportServiceMock.Setup(e => e.GenerateEmployeesExcel(It.IsAny<IEnumerable<EmployeeDto>>()))
            .Throws(new Exception("Export fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));

        _dialogMock.Setup(d => d.ShowAsync<SendEmployeeToDeviceDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenSendInternalToDeviceDialog", emp));

        // ServerReload failure branch
        SenderMock.Setup(s => s.Send(It.IsAny<GetEmployeesWithPaginationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PaginatedEmployeesDto>.Failure("DB error"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "ExportToExcel"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadEmployees"));
    }

    [Fact]
    public async Task Employees_ExternalTabCrudAndQueryParamAlta_CoversAllBranches()
    {
        var intBranchId = Guid.NewGuid();
        var extBranchId = Guid.NewGuid();
        var emp = MakeEmployee("101", intBranchId);
        var extEmp = MakeExternalEmployee(extBranchId);
        SetupBaseCatalogs(intBranchId, extBranchId, emp, extEmp);

        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Cancel()));

        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/employees?alta=999");
        var cut = RenderComponent<Employees>();

        // Switch to external tab
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OnTabChanged", 1));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OnExternalSearch", "Ana"));

        // Create external via EmployeeDialogResult and direct CreateExternalEmployeeCommand
        var createExtCmd = new CreateExternalEmployeeCommand(extBranchId.ToString(), "2002", "Maria", "Sol");
        SenderMock.Setup(s => s.Send(createExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(extEmp));
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { CreateExternalCommand = createExtCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        SenderMock.Setup(s => s.Send(createExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createExtCmd)));
        SenderMock.Setup(s => s.Send(createExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));
        SenderMock.Setup(s => s.Send(createExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog", new object?[] { null }));

        // Edit external via OpenEditExternalDialog + OpenEditDialog (both dialogResult and direct command)
        var updateExtCmd = new UpdateExternalEmployeeCommand(
            extEmp.Id, extBranchId.ToString(), "2001", "Ana", "Lopez", null, null, "Dev", "TI", EmployeeStatus.Alta, "999");

        SenderMock.Setup(s => s.Send(updateExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(extEmp));
        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(new EmployeeDialogResult { UpdateExternalCommand = updateExtCmd })));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditExternalDialog", extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        SenderMock.Setup(s => s.Send(updateExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditExternalDialog", extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        _dialogMock.Setup(d => d.ShowAsync<EmployeeDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateExtCmd)));
        SenderMock.Setup(s => s.Send(updateExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditExternalDialog", extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        SenderMock.Setup(s => s.Send(updateExtCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditExternalDialog", extEmp));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", emp));

        // Delete external (success + failure)
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteExternalEmployee", extEmp));
        SenderMock.Setup(s => s.Send(It.IsAny<DeleteExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteExternalEmployee", extEmp));

        // Send external to device
        _dialogMock.Setup(d => d.ShowAsync<SendEmployeeToDeviceDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenSendToDeviceDialog", extEmp));

        // LoadExternalEmployees error branch
        SenderMock.Setup(s => s.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Failure("ext err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadExternalEmployees"));
    }
}
