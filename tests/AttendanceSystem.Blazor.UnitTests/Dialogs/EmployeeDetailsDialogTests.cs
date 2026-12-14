using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Devices.Commands.SendEmployeeToDevice;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class EmployeeDetailsDialogTests : BlazorTestBase
{
    private static EmployeeDto CreateRichEmployee(
        ShiftType shiftType = ShiftType.Rotativo,
        EmployeeStatus status = EmployeeStatus.Alta,
        DevicePrivilege privilege = DevicePrivilege.SuperAdmin) => new()
        {
            Id = "EMP-100",
            FirstName = "Carlos",
            LastName = "Mendoza",
            FullName = "Carlos Mendoza",
            DepartmentName = "Sistemas",
            PositionName = "Desarrollador",
            BranchName = "Matriz",
            HireDate = new DateTime(2023, 5, 1),
            Status = status,
            ShiftType = shiftType,
            ScheduleName = "Matutino",
            RestDayName = "Domingo",
            Photo = "AQID",
            CardNumber = "998877",
            DevicePassword = "1234",
            FingerprintCount = 3,
            HasFace = true,
            DevicePrivilege = privilege,
            CreatedAt = new DateTime(2023, 5, 1, 10, 0, 0, DateTimeKind.Utc),
            CreatedBy = "admin",
            UpdatedAt = new DateTime(2025, 1, 10, 12, 0, 0, DateTimeKind.Utc),
            UpdatedBy = "supervisor",
            StatusPeriods = new List<StatusPeriodDto>
        {
            new(EmployeeStatus.Vacaciones, new DateTime(2025, 7, 1), new DateTime(2025, 7, 15)),
            new(EmployeeStatus.BajaTemporal, new DateTime(2025, 9, 1), null)
        }
        };

    private static List<DeviceDto> CreateDevices() => new()
    {
        new() { DeviceId = "dev-1", Name = "Reloj Hikvision", IpAddress = "192.168.1.10", Status = "En Línea", IsActive = true, Brand = DeviceBrand.Hikvision, DownloadMethod = DeviceDownloadMethod.Sdk, DeviceType = "acc" },
        new() { DeviceId = "dev-2", Name = "Reloj ZKTeco ADMS", IpAddress = "192.168.1.11", Status = "Desconectado", IsActive = true, Brand = DeviceBrand.ZKTeco, DownloadMethod = DeviceDownloadMethod.Adms, DeviceType = "att" },
        new() { DeviceId = "dev-3", Name = "Reloj Inactivo", IpAddress = "192.168.1.12", Status = "Desconectado", IsActive = false, Brand = DeviceBrand.ZKTeco, DownloadMethod = DeviceDownloadMethod.Sdk }
    };

    [Fact]
    public async Task EmployeeDetailsDialog_RichEmployee_CoversAllFourTabsAndActions()
    {
        var employee = CreateRichEmployee(ShiftType.Rotativo, EmployeeStatus.Alta, DevicePrivilege.SuperAdmin);
        var devices = CreateDevices();
        var auditLogs = new List<EmployeeAuditLogDto>
        {
            new()
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Action = "Alta de Empleado",
                Timestamp = DateTime.UtcNow.AddDays(-10),
                UserName = "admin",
                Details = "Registro inicial del empleado"
            },
            new()
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Action = "Cambio de Estado",
                Timestamp = DateTime.UtcNow.AddDays(-5),
                UserName = "",
                Changes = new List<EmployeeAuditFieldChangeDto>
                {
                    new() { DisplayName = "Estado", OldValue = "Alta", NewValue = "Vacaciones" }
                }
            },
            new()
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Action = "Actualización",
                Timestamp = DateTime.UtcNow.AddDays(-1),
                UserName = "rrhh",
                Changes = new List<EmployeeAuditFieldChangeDto>
                {
                    new() { DisplayName = "Tarjeta", OldValue = null, NewValue = "998877" }
                }
            }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(employee));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(devices));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeAuditLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeAuditLogDto>>.Success(auditLogs));
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateEmployeeDevicePrivilegeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Success(true));

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<EmployeeDetailsDialog> { { x => x.EmployeeId, employee.Id } };
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<EmployeeDetailsDialog>("Detalles", parameters));

        // Tab 1: General
        comp.Markup.Should().Contain("Carlos Mendoza");
        comp.Markup.Should().Contain("Rotativo");
        comp.Markup.Should().Contain("Baja temporal");
        comp.Markup.Should().Contain("sin fecha de regreso");

        // Tab 2: Biometría y Acceso
        var bioTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Biometría"));
        await comp.InvokeAsync(() => bioTab.Click());
        comp.Markup.Should().Contain("998877");
        comp.Markup.Should().Contain("Super Administrador");

        // Tab 3: Sincronización (Hikvision auto-normalizes SuperAdmin -> Admin, so SavePrivilege button appears!)
        var syncTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Sincronización"));
        await comp.InvokeAsync(() => syncTab.Click());
        comp.Markup.Should().Contain("Protocolo ISAPI");
        comp.Markup.Should().Contain("Guardar Privilegio");

        // SavePrivilege success
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Guardar Privilegio")).Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<UpdateEmployeeDevicePrivilegeCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Switch device to ZKTeco ADMS & change privilege
        var deviceSelect = comp.FindComponents<MudSelect<string>>().First();
        await comp.InvokeAsync(() => deviceSelect.Instance.ValueChanged.InvokeAsync("dev-2"));
        comp.Markup.Should().Contain("Protocolo ADMS");

        var privSelect = comp.FindComponent<MudSelect<DevicePrivilege>>();
        await comp.InvokeAsync(() => privSelect.Instance.ValueChanged.InvokeAsync(DevicePrivilege.Registrar));

        // SavePrivilege failure & exception
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateEmployeeDevicePrivilegeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("No autorizado"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Guardar Privilegio")).Click());

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateEmployeeDevicePrivilegeCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB error"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Guardar Privilegio")).Click());

        // SendToDevice success, failure, exception
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Dispositivo")).Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Failure("Reloj offline"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Dispositivo")).Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Socket error"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Dispositivo")).Click());

        // Tab 4: Bitácora de Cambios
        var auditTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Bitácora"));
        await comp.InvokeAsync(() => auditTab.Click());
        comp.Markup.Should().Contain("Alta de Empleado");
        comp.Markup.Should().Contain("Registro inicial del empleado");
        comp.Markup.Should().Contain("Cambio de Estado");

        // Close with _hasUpdated == true
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task EmployeeDetailsDialog_FailureOnLoad_CancelsDialog()
    {
        MediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Failure("No encontrado"));

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<EmployeeDetailsDialog> { { x => x.EmployeeId, "MISSING" } };
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<EmployeeDetailsDialog>("Detalles", parameters));

        var result = await dialogRef.Result;
        result!.Canceled.Should().BeTrue();
    }

    [Fact]
    public async Task EmployeeDetailsDialog_MinimalEmployeeAndEmptyAudit_CoversFallbackBranches()
    {
        var employee = new EmployeeDto
        {
            Id = "EMP-200",
            FirstName = "Ana",
            LastName = "Perez",
            FullName = "Ana Perez",
            Status = EmployeeStatus.BajaTemporal,
            ShiftType = ShiftType.Matutino,
            HasFace = false,
            DevicePrivilege = DevicePrivilege.User
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(employee));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(new List<DeviceDto>()));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeAuditLogsQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Audit failed"));

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<EmployeeDetailsDialog> { { x => x.EmployeeId, employee.Id } };
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<EmployeeDetailsDialog>("Detalles", parameters));

        comp.Markup.Should().Contain("Sin horario asignado");
        comp.Markup.Should().Contain("Histórico");

        var auditTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Bitácora"));
        await comp.InvokeAsync(() => auditTab.Click());
        comp.Markup.Should().Contain("No se han registrado modificaciones");

        // Close without updates -> Cancel
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        var res = await dialogRef.Result;
        res!.Canceled.Should().BeTrue();
    }
}
