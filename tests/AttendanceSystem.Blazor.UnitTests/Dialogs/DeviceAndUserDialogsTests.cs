using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceByDownloadLog;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Devices.Commands.CreateDevice;
using AttendanceSystem.Application.Features.Devices.Commands.SendBranchEmployeesToDevice;
using AttendanceSystem.Application.Features.Devices.Commands.SendEmployeeToDevice;
using AttendanceSystem.Application.Features.Devices.Commands.UpdateDevice;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Application.Features.Users;
using AttendanceSystem.Application.Features.Users.Commands.CreateUser;
using AttendanceSystem.Application.Features.Users.Commands.UpdateUser;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class DeviceAndUserDialogsTests : BlazorTestBase
{
    private readonly Mock<IAuthoritativeTimeZoneResolver> _tzResolverMock = new();
    private readonly Mock<IDeviceDiscoveryService> _discoveryMock = new();

    public DeviceAndUserDialogsTests()
    {
        _tzResolverMock
            .Setup(r => r.GetSystemDefaultTimeZoneAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync("America/Mexico_City");
        Services.AddSingleton(_tzResolverMock.Object);
        Services.AddSingleton(_discoveryMock.Object);
    }

    [Fact]
    public async Task DeviceDialog_CreateAndEdit_ZKTecoAndHikvision_SubmitsCommands()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // 1. Create ZKTeco -> switch to Hikvision -> switch back to ZKTeco ADMS -> submit
        var createRef = await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDialog>("Nuevo Reloj"));

        var textFields = comp.FindComponents<MudTextField<string>>();
        await comp.InvokeAsync(() => textFields.First(t => t.Instance.Label == "Nombre").Instance.ValueChanged.InvokeAsync("Reloj Entrada"));
        await comp.InvokeAsync(() => textFields.First(t => t.Instance.Label == "Dirección IP").Instance.ValueChanged.InvokeAsync("192.168.1.99"));

        // Switch Brand to Hikvision (auto-sets port 80 & username admin)
        var brandSelect = comp.FindComponent<MudSelect<DeviceBrand>>();
        await comp.InvokeAsync(() => brandSelect.Instance.ValueChanged.InvokeAsync(DeviceBrand.Hikvision));
        comp.Markup.Should().Contain("Credenciales (Hikvision)");

        // Switch back to ZKTeco (auto-sets port 4370)
        await comp.InvokeAsync(() => brandSelect.Instance.ValueChanged.InvokeAsync(DeviceBrand.ZKTeco));

        // Switch method to ADMS and set SerialNumber
        var methodSelect = comp.FindComponent<MudSelect<DeviceDownloadMethod>>();
        await comp.InvokeAsync(() => methodSelect.Instance.ValueChanged.InvokeAsync(DeviceDownloadMethod.Adms));
        await comp.InvokeAsync(() => comp.FindComponents<MudTextField<string>>()
            .First(t => t.Instance.Label!.Contains("Número de Serie")).Instance.ValueChanged.InvokeAsync("SN-ADMS-001"));

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        var createRes = await createRef.Result;
        createRes!.Canceled.Should().BeFalse();
        createRes.Data.Should().BeOfType<CreateDeviceCommand>();

        // 2. Edit Hikvision with custom timezone -> Submit UpdateDeviceCommand
        var deviceId = Guid.NewGuid().ToString();
        var editParams = new DialogParameters<DeviceDialog>
        {
            { x => x.DeviceId, deviceId },
            { x => x.Name, "Reloj Hik" },
            { x => x.IpAddress, "10.0.0.2" },
            { x => x.Port, 80 },
            { x => x.Brand, DeviceBrand.Hikvision },
            { x => x.TimeZoneId, "Etc/CustomZone" },
            { x => x.Username, "admin" }
        };
        var editRef = await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDialog>("Editar Reloj", editParams));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        var editRes = await editRef.Result;
        editRes!.Canceled.Should().BeFalse();
        editRes.Data.Should().BeOfType<UpdateDeviceCommand>();
    }

    [Fact]
    public async Task SendBranchEmployeesToDeviceDialog_CoversAllResultBranches()
    {
        var branchId = Guid.NewGuid();
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto>
            {
                new() { Id = branchId, Code = "01", Name = "Matriz" }
            }));

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<SendBranchEmployeesToDeviceDialog>
        {
            { x => x.DeviceId, "dev-1" },
            { x => x.DeviceName, "Reloj ADMS" },
            { x => x.IsAdms, true }
        };
        var dialogRef = await comp.InvokeAsync(() => dialogService.ShowAsync<SendBranchEmployeesToDeviceDialog>("Enviar Sucursal", parameters));

        // Failure branch
        MediatorMock.Setup(m => m.Send(It.IsAny<SendBranchEmployeesToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SendBranchEmployeesToDeviceResult>.Failure("Sin conexión"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar Sucursal")).Click());

        // Total == 0 branch
        MediatorMock.Setup(m => m.Send(It.IsAny<SendBranchEmployeesToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SendBranchEmployeesToDeviceResult>.Success(new SendBranchEmployeesToDeviceResult(0, 0, Array.Empty<string>())));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar Sucursal")).Click());

        // Cancelled exception branch
        MediatorMock.Setup(m => m.Send(It.IsAny<SendBranchEmployeesToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar Sucursal")).Click());

        // Unexpected exception branch
        MediatorMock.Setup(m => m.Send(It.IsAny<SendBranchEmployeesToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Error socket"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar Sucursal")).Click());

        // Partial success with failed & cancelled flags + progress callback
        MediatorMock.Setup(m => m.Send(It.IsAny<SendBranchEmployeesToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SendBranchEmployeesToDeviceCommand cmd, CancellationToken _) =>
            {
                cmd.Progress?.Report(new SendBranchEmployeesProgress(1, 3, "Enviando 101"));
                return Result<SendBranchEmployeesToDeviceResult>.Success(
                    new SendBranchEmployeesToDeviceResult(3, 1, new[] { "102 - Ana" }, Cancelled: true));
            });
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar Sucursal")).Click());

        comp.Markup.Should().Contain("Se enviaron 1 de 3 empleados");
        comp.Markup.Should().Contain("102 - Ana");
        comp.Markup.Should().Contain("Este reloj usa ADMS");

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        var res = await dialogRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task SendEmployeeToDeviceDialog_CoversEmptyErrorAndSendSuccess()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // 1. Empty devices
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Failure("Error red"));
        var emptyRef = await comp.InvokeAsync(() => dialogService.ShowAsync<SendEmployeeToDeviceDialog>("Enviar", new DialogParameters<SendEmployeeToDeviceDialog>
        {
            { x => x.EmployeeId, "101" }, { x => x.EmployeeDisplayId, "101" }, { x => x.EmployeeName, "Juan" }
        }));
        comp.Markup.Should().Contain("No hay relojes checadores");
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cancelar").Click());

        // 2. Populated devices + IsExternal + failure + exception + success
        var devices = new List<DeviceDto>
        {
            new() { DeviceId = "d1", Name = "Reloj 1", IpAddress = "10.0.0.1", Port = 4370, Status = "En Línea", Brand = DeviceBrand.ZKTeco, DownloadMethod = DeviceDownloadMethod.Sdk },
            new() { DeviceId = "d2", Name = "Reloj 2", IpAddress = "10.0.0.2", Port = 80, Status = "Offline", Brand = DeviceBrand.Hikvision, DownloadMethod = DeviceDownloadMethod.Sdk }
        };
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(devices));

        var sendRef = await comp.InvokeAsync(() => dialogService.ShowAsync<SendEmployeeToDeviceDialog>("Enviar", new DialogParameters<SendEmployeeToDeviceDialog>
        {
            { x => x.EmployeeId, "101" }, { x => x.EmployeeDisplayId, "101" }, { x => x.EmployeeName, "Juan" }, { x => x.IsExternal, true }
        }));
        comp.Markup.Should().Contain("sucursal externa");

        // Switch device
        var devSelect = comp.FindComponent<MudSelect<string>>();
        await comp.InvokeAsync(() => devSelect.Instance.ValueChanged.InvokeAsync("d2"));

        // Failure
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Failure("No responde"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Reloj")).Click());

        // Exception
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Timeout"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Reloj")).Click());

        // Success
        MediatorMock.Setup(m => m.Send(It.IsAny<SendEmployeeToDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Success(true));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Enviar a Reloj")).Click());

        var res = await sendRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task UserDialog_CreateEditBuiltInAdminAndError_CoversAllBranches()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // 1. Creation mode
        MediatorMock.Setup(m => m.Send(It.IsAny<CreateUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("new-user-id");
        var createRef = await comp.InvokeAsync(() => dialogService.ShowAsync<UserDialog>("Nuevo Usuario"));
        var fields = comp.FindComponents<MudTextField<string>>();
        await comp.InvokeAsync(() => fields.First(f => f.Instance.Label == "Usuario").Instance.ValueChanged.InvokeAsync("jdoe"));
        await comp.InvokeAsync(() => fields.First(f => f.Instance.Label == "Nombre Completo").Instance.ValueChanged.InvokeAsync("John Doe"));
        await comp.InvokeAsync(() => fields.First(f => f.Instance.Label == "Correo Electrónico").Instance.ValueChanged.InvokeAsync("jdoe@test.com"));
        await comp.InvokeAsync(() => fields.First(f => f.Instance.Label == "Contraseña").Instance.ValueChanged.InvokeAsync("Secret123!"));
        await comp.InvokeAsync(() => comp.FindComponent<MudForm>().Instance.ValidateAsync());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        var createRes = await createRef.Result;
        createRes!.Canceled.Should().BeFalse();

        // 2. Edit built-in admin + exception then success
        var adminUser = new UserDto("u-1", "admin", "admin@test.com", "Admin Sistema", true, new List<string> { "Administrador" });
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateUserCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Error guardar"));
        var editRef = await comp.InvokeAsync(() => dialogService.ShowAsync<UserDialog>("Editar Usuario",
            new DialogParameters<UserDialog> { { x => x.User, adminUser } }));
        comp.Markup.Should().Contain("Administrador del sistema");
        await comp.InvokeAsync(() => comp.FindComponent<MudForm>().Instance.ValidateAsync());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Unit.Value);
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        var editRes = await editRef.Result;
        editRes!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task DeviceDiscoveryDialog_CoversEmptyErrorSingleAndMultiSelection()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // 1. Error then empty then single pre-selected
        _discoveryMock.SetupSequence(d => d.DiscoverDevicesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("UDP blocked"))
            .ReturnsAsync(Array.Empty<DiscoveredDeviceDto>())
            .ReturnsAsync(new List<DiscoveredDeviceDto>
            {
                new("192.168.1.50", "SN1", "ZK-1", "AA:BB", "6.60", 4370)
            });

        var dRef = await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDiscoveryDialog>("Buscar"));
        comp.Markup.Should().Contain("No se encontraron dispositivos");

        // Re-scan -> empty
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Volver a Escanear")).Click());
        // Re-scan -> 1 device (auto-selected)
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Volver a Escanear")).Click());
        comp.Markup.Should().Contain("ZK-1");

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Seleccionar").Click());
        var res = await dRef.Result;
        res!.Canceled.Should().BeFalse();
        res.Data.Should().BeOfType<DiscoveredDeviceDto>();
    }

    [Fact]
    public async Task DownloadLogDetailsDialog_CoversSuccessFailedAndLoadRecords()
    {
        var log = DownloadLog.Create(DeviceId.From(Guid.NewGuid().ToString()), DownloadType.Manual, "u1", "admin", DateTime.Today.AddDays(-1), DateTime.Today);
        log.MarkAsSuccessful(10, 2);

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceByDownloadLogQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AttendanceLogViewDto>
            {
                new() { EmployeeId = "101", EmployeeName = "Mario", CheckTime = DateTime.Now, VerifyMethod = "Huella", EntryType = "Entrada" }
            });

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dRef = await comp.InvokeAsync(() => dialogService.ShowAsync<DownloadLogDetailsDialog>("Detalles",
            new DialogParameters<DownloadLogDetailsDialog>
            {
                { x => x.Log, log },
                { x => x.DeviceName, "Reloj 1" }
            }));

        comp.Markup.Should().Contain("Exitoso");
        // Show details
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Ver Detalles")).Click());
        comp.Markup.Should().Contain("Mario");
        // Hide details
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Ocultar Detalles")).Click());
        // Show again (cached branch)
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Ver Detalles")).Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());

        // Failed log branch
        var failedLog = DownloadLog.Create(DeviceId.From(Guid.NewGuid().ToString()), DownloadType.Automatic, null, null);
        failedLog.MarkAsFailed("Timeout TCP");
        await comp.InvokeAsync(() => dialogService.ShowAsync<DownloadLogDetailsDialog>("Error",
            new DialogParameters<DownloadLogDetailsDialog> { { x => x.Log, failedLog }, { x => x.DeviceName, "Reloj 2" } }));
        comp.Markup.Should().Contain("Fallido");
        comp.Markup.Should().Contain("Timeout TCP");
    }
}
