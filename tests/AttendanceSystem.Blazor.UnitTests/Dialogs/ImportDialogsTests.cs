using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.DTOs.Import;
using AttendanceSystem.Application.Features.Branches.Commands.CreateBranch;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Departments.Commands.CreateDepartment;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Positions.Commands.CreatePosition;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class ImportDialogsTests : BlazorTestBase
{
    private static IBrowserFile CreateFakeFile(string name, byte[]? content = null)
    {
        var mock = new Mock<IBrowserFile>();
        mock.SetupGet(f => f.Name).Returns(name);
        mock.SetupGet(f => f.Size).Returns((content ?? new byte[] { 1, 2, 3 }).Length);
        mock.Setup(f => f.OpenReadStream(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(() => new MemoryStream(content ?? new byte[] { 1, 2, 3 }));
        return mock.Object;
    }

    [Fact]
    public async Task ImportBranchesDialog_CoversDownloadValidationParseAndSubmit()
    {
        ImportServiceMock.Setup(s => s.GenerateBranchesTemplate()).Returns(new byte[] { 1, 2, 3 });

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ImportBranchesDialog>("Importar Sucursales"));

        // Download template success & exception
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());
        ImportServiceMock.Setup(s => s.GenerateBranchesTemplate()).Throws(new Exception("IO fail"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());

        var uploader = comp.FindComponent<MudFileUpload<IBrowserFile>>();

        // Non-xlsx file
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("bad.csv")));

        // Parse errors with 0 valid entries
        ImportServiceMock.Setup(s => s.ParseBranchesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportBranchDto> { Errors = new List<string> { "Fila 2 inválida" } });
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("branches.xlsx")));
        comp.Markup.Should().Contain("Fila 2 inválida");

        // All failing commands -> warning branch (doesn't close dialog)
        ImportServiceMock.Setup(s => s.ParseBranchesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportBranchDto>
            {
                ValidEntries = new List<ImportBranchDto>
                {
                    new("B1", "Sucursal 1", "Dir 1"),
                    new("B2", "Sucursal 2", "Dir 2")
                }
            });
        MediatorMock.SetupSequence(m => m.Send(It.IsAny<CreateBranchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("Duplicado"))
            .ThrowsAsync(new Exception("DB crash"));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("branches.xlsx")));
        comp.Markup.Should().Contain("Fallidos: 2");

        // Empty valid entries -> info branch
        ImportServiceMock.Setup(s => s.ParseBranchesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportBranchDto>());
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("branches.xlsx")));

        // Success -> closes dialog Ok
        ImportServiceMock.Setup(s => s.ParseBranchesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportBranchDto>
            {
                ValidEntries = new List<ImportBranchDto> { new("B3", "Sucursal 3", "Dir 3") }
            });
        MediatorMock.Setup(m => m.Send(It.IsAny<CreateBranchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("branches.xlsx")));

        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task ImportDepartmentsDialog_CoversDownloadValidationParseAndSubmit()
    {
        ImportServiceMock.Setup(s => s.GenerateDepartmentsTemplate()).Returns(new byte[] { 1, 2, 3 });

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ImportDepartmentsDialog>("Importar Departamentos"));

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());
        ImportServiceMock.Setup(s => s.GenerateDepartmentsTemplate()).Throws(new Exception("err"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());

        var uploader = comp.FindComponent<MudFileUpload<IBrowserFile>>();
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("bad.txt")));

        ImportServiceMock.Setup(s => s.ParseDepartmentsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportDepartmentDto> { Errors = new List<string> { "Columna faltante" } });
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("depts.xlsx")));

        ImportServiceMock.Setup(s => s.ParseDepartmentsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportDepartmentDto>
            {
                ValidEntries = new List<ImportDepartmentDto>
                {
                    new("TI", "Sistemas"),
                    new("RH", "Recursos Humanos")
                }
            });
        MediatorMock.SetupSequence(m => m.Send(It.IsAny<CreateDepartmentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("Error"))
            .ThrowsAsync(new Exception("Boom"));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("depts.xlsx")));

        ImportServiceMock.Setup(s => s.ParseDepartmentsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportDepartmentDto>());
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("depts.xlsx")));

        ImportServiceMock.Setup(s => s.ParseDepartmentsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportDepartmentDto>
            {
                ValidEntries = new List<ImportDepartmentDto> { new("Ventas", "Comercial") }
            });
        MediatorMock.Setup(m => m.Send(It.IsAny<CreateDepartmentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("depts.xlsx")));

        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task ImportPositionsDialog_CoversDownloadValidationParseAndSubmit()
    {
        ImportServiceMock.Setup(s => s.GeneratePositionsTemplate()).Returns(new byte[] { 1, 2, 3 });

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ImportPositionsDialog>("Importar Puestos"));

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());
        ImportServiceMock.Setup(s => s.GeneratePositionsTemplate()).Throws(new Exception("err"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());

        var uploader = comp.FindComponent<MudFileUpload<IBrowserFile>>();
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("bad.csv")));

        ImportServiceMock.Setup(s => s.ParsePositionsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportPositionDto> { Errors = new List<string> { "Error hoja" } });
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("pos.xlsx")));

        ImportServiceMock.Setup(s => s.ParsePositionsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportPositionDto>
            {
                ValidEntries = new List<ImportPositionDto>
                {
                    new("Analista", "Desc", 15000m),
                    new("Gerente", "Desc", 30000m)
                }
            });
        MediatorMock.SetupSequence(m => m.Send(It.IsAny<CreatePositionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("Error"))
            .ThrowsAsync(new Exception("Boom"));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("pos.xlsx")));

        ImportServiceMock.Setup(s => s.ParsePositionsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportPositionDto>());
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("pos.xlsx")));

        ImportServiceMock.Setup(s => s.ParsePositionsAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportPositionDto>
            {
                ValidEntries = new List<ImportPositionDto> { new("Operador", "Desc", 10000m) }
            });
        MediatorMock.Setup(m => m.Send(It.IsAny<CreatePositionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("pos.xlsx")));

        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task ImportEmployeesDialog_CoversCatalogMappingValidationAndSubmit()
    {
        var branchId = Guid.NewGuid();
        var deptId = Guid.NewGuid();
        var posId = Guid.NewGuid();
        var matutinoShift = new ShiftDto { Id = Guid.NewGuid(), Name = "Matutino", ShiftType = ShiftType.Matutino };
        var rotativoShift = new ShiftDto { Id = Guid.NewGuid(), Name = "Rotativo", ShiftType = ShiftType.Rotativo };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto> { new() { Id = branchId, Name = "Matriz" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new List<DepartmentDto> { new() { Id = deptId, Name = "TI" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new List<PositionDto> { new() { Id = posId, Name = "Dev" } }));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new List<ShiftDto> { matutinoShift, rotativoShift }));

        ImportServiceMock.Setup(s => s.GenerateEmployeesTemplate()).Returns(new byte[] { 1, 2, 3 });

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ImportEmployeesDialog>("Importar Empleados"));

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Descargar Formato")).Click());
        var uploader = comp.FindComponent<MudFileUpload<IBrowserFile>>();

        // Non-xlsx
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("emps.csv")));

        // Parse errors only
        ImportServiceMock.Setup(s => s.ParseEmployeesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportEmployeeDto> { Errors = new List<string> { "Hoja vacía" } });
        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("emps.xlsx")));

        // Mixed mapping errors (missing branch/dept/pos/shift + rotativo) + valid female/male entries
        ImportServiceMock.Setup(s => s.ParseEmployeesAsync(It.IsAny<Stream>()))
            .ReturnsAsync(new ImportResult<ImportEmployeeDto>
            {
                ValidEntries = new List<ImportEmployeeDto>
                {
                    new("E1", "Ana", "G", "a@b.com", "Unknown", "TI", "Dev", "F", DateTime.Today, "Matutino"),
                    new("E2", "Ana", "G", "a@b.com", "Matriz", "Unknown", "Dev", "F", DateTime.Today, "Matutino"),
                    new("E3", "Ana", "G", "a@b.com", "Matriz", "TI", "Unknown", "M", DateTime.Today, "Matutino"),
                    new("E4", "Ana", "G", "a@b.com", "Matriz", "TI", "Dev", "M", DateTime.Today, "NoExiste"),
                    new("E5", "Ana", "G", "a@b.com", "Matriz", "TI", "Dev", "M", DateTime.Today, "Rotativo"),
                    new("E6", "Luis", "P", "l@b.com", "Matriz", "TI", "Dev", "F", DateTime.Today, "Matutino"),
                    new("E7", "Eva", "R", "e@b.com", "Matriz", "TI", "Dev", "M", DateTime.Today, "Matutino")
                }
            });
        MediatorMock.SetupSequence(m => m.Send(It.IsAny<CreateEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Failure("ID duplicado"))
            .ReturnsAsync(Result<EmployeeDto>.Success(new EmployeeDto { Id = "E7" }));

        await comp.InvokeAsync(() => uploader.Instance.FilesChanged.InvokeAsync(CreateFakeFile("emps.xlsx")));

        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }
}
