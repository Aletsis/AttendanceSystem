using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Devices.Clock;
using AttendanceSystem.Application.Features.Devices.Commands.ClearDeviceLogs;
using AttendanceSystem.Application.Features.Devices.Commands.DeleteDeviceUser;
using AttendanceSystem.Application.Features.Devices.Commands.DeleteDeviceUserFingerprints;
using AttendanceSystem.Application.Features.Devices.Commands.QueryDeviceOptions;
using AttendanceSystem.Application.Features.Devices.Commands.RefreshDeviceInfo;
using AttendanceSystem.Application.Features.Devices.Commands.ResetDeviceToFactory;
using AttendanceSystem.Application.Features.Devices.Commands.SetDeviceTime;
using AttendanceSystem.Application.Features.Devices.Queries;
using AttendanceSystem.Application.Features.Devices.Queries.GetDeviceUsers;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Services;
using AttendanceSystem.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class DeviceDetailsDialogTests : BlazorTestBase
{
    private readonly Mock<IDeviceQueries> _deviceQueriesMock = new();
    private readonly Mock<ITimeNormalizer> _timeNormalizerMock = new();
    private readonly Mock<IAuthoritativeTimeZoneResolver> _tzResolverMock = new();

    public DeviceDetailsDialogTests()
    {
        _tzResolverMock
            .Setup(r => r.ResolveForDeviceAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("America/Mexico_City");
        _timeNormalizerMock
            .Setup(n => n.ToCivilTime(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns((DateTime utc, string _) => utc.AddHours(-6));

        Services.AddSingleton(_deviceQueriesMock.Object);
        Services.AddSingleton(new DeviceClockService(_timeNormalizerMock.Object, _tzResolverMock.Object));
    }

    private static DeviceDto CreateFullDevice(
        DeviceBrand brand = DeviceBrand.ZKTeco,
        DeviceDownloadMethod method = DeviceDownloadMethod.Adms,
        string status = "En Línea",
        string? deviceType = "att") => new()
        {
            DeviceId = Guid.NewGuid().ToString(),
            Name = "Reloj Entrada Principal",
            IpAddress = "192.168.1.50",
            Port = 4370,
            Location = "Recepción",
            IsActive = true,
            Status = status,
            Brand = brand,
            DownloadMethod = method,
            SerialNumber = "ZK-SN-12345",
            FirmwareVersion = "Ver 6.60",
            SdkVersion = "6.3.1",
            PushVersion = "2.4.1",
            Platform = "ZMM220_TFT",
            DeviceType = deviceType,
            MacAddress = "00:17:61:10:22:33",
            LastDownloadAt = new DateTime(2026, 3, 10, 14, 30, 0),
            TotalDownloadCount = 42,
            ShouldClearAfterDownload = true,
            RealtimeEnabled = true,
            UserCount = 50,
            UserCapacity = 100,         // 50% -> Success
            FingerprintCount = 80,
            FingerprintCapacity = 100,  // 80% -> Warning
            FaceCount = 95,
            FaceCapacity = 100,         // 95% -> Error
            AttendanceRecordCount = 5000,
            AttendanceRecordCapacity = 100000
        };

    [Fact]
    public async Task DeviceDetailsDialog_FullDevice_RendersAllInfoAndRefreshes()
    {
        var device = CreateFullDevice(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, "En Línea", "acc");
        var updatedDevice = CreateFullDevice(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, "Error", "att") with
        {
            DeviceId = device.DeviceId,
            Name = "Reloj Actualizado"
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _deviceQueriesMock.Setup(q => q.GetDeviceByIdAsync(device.DeviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(updatedDevice);

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<DeviceDetailsDialog> { { x => x.Device, device } };

        await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDetailsDialog>("Detalles", parameters));

        comp.Markup.Should().Contain("Reloj Entrada Principal");
        comp.Markup.Should().Contain("ZK-SN-12345");
        comp.Markup.Should().Contain("Control de Acceso (acc)");
        comp.Markup.Should().Contain("Tiempo Real");
        comp.Markup.Should().Contain("50.0%");
        comp.Markup.Should().Contain("80.0%");
        comp.Markup.Should().Contain("95.0%");

        // Click RefreshInfo (success)
        var refreshBtn = comp.FindAll("button").First(b => b.TextContent.Contains("Actualizar Información"));
        await comp.InvokeAsync(() => refreshBtn.Click());
        comp.Markup.Should().Contain("Reloj Actualizado");

        // RefreshInfo failure
        MediatorMock.Setup(m => m.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Sin conexión"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Actualizar Información")).Click());

        // RefreshInfo exception
        MediatorMock.Setup(m => m.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Timeout"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Actualizar Información")).Click());

        // Close button
        var closeBtn = comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar");
        await comp.InvokeAsync(() => closeBtn.Click());
    }

    [Fact]
    public async Task DeviceDetailsDialog_MinimalDevice_RendersFallbacksAndUnsupportedHardware()
    {
        var device = new DeviceDto
        {
            DeviceId = Guid.NewGuid().ToString(),
            Name = "Reloj Básico",
            IpAddress = "10.0.0.5",
            Port = 4370,
            IsActive = false,
            Status = "Desconectado",
            Brand = DeviceBrand.Hikvision,
            DownloadMethod = DeviceDownloadMethod.Sdk,
            DeviceType = "",
            FingerprintCapacity = 0,
            FaceCapacity = 0
        };

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<DeviceDetailsDialog> { { x => x.Device, device } };

        await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDetailsDialog>("Detalles", parameters));

        comp.Markup.Should().Contain("Inactivo");
        comp.Markup.Should().Contain("No disponible");
        comp.Markup.Should().Contain("No especificado");
        comp.Markup.Should().Contain("No soportado por el hardware");
        comp.Markup.Should().Contain("Nunca");
    }

    [Fact]
    public async Task DeviceDetailsDialog_UsersTab_LoadsFiltersAndDeletesUsersAndFingerprints()
    {
        var device = CreateFullDevice(DeviceBrand.ZKTeco, DeviceDownloadMethod.Adms, "En Línea", "custom");
        var users = new List<DeviceUserDto>
        {
            new("10", "Admin Uno", "", 14, true),
            new("2", "Usuario Dos", "", 0, true),
            new("ABC", "Registrador", "", 2, false),
            new("5", "Admin Normal", "", 6, true)
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetDeviceUsersQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<DeviceUserDto>>.Success(users));
        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteDeviceUserFingerprintsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteDeviceUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var dialogMock = new Mock<IDialogService>();
        dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);

        var comp = RenderComponent<MudDialogProvider>();
        var realDialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<DeviceDetailsDialog> { { x => x.Device, device } };
        await comp.InvokeAsync(() => realDialogService.ShowAsync<DeviceDetailsDialog>("Detalles", parameters));

        // Switch to Usuarios tab
        var usersTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Usuarios"));
        await comp.InvokeAsync(() => usersTab.Click());

        // Click Cargar Usuarios
        var loadBtn = comp.FindAll("button").First(b => b.TextContent.Contains("Cargar Usuarios"));
        await comp.InvokeAsync(() => loadBtn.Click());

        comp.Markup.Should().Contain("Admin Uno");
        comp.Markup.Should().Contain("Usuario Dos");

        // Filter by privilege using MudSelect
        var select = comp.FindComponent<MudSelect<int?>>();
        await comp.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync((int)DevicePrivilege.SuperAdmin));
        comp.Markup.Should().Contain("Admin Uno");

        // Reset filter
        await comp.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(null));

        // Click DeleteFingerprints and confirm in MudMessageBox
        var fpBtns = comp.FindAll("button").Where(b => b.InnerHtml.Contains("M17.81") || b.GetAttribute("aria-label") == "Borrar Huellas").ToList();
        var iconBtns = comp.FindComponents<MudIconButton>();
        var fpBtn = iconBtns.First(b => b.Instance.Icon == Icons.Material.Filled.Fingerprint);
        await comp.InvokeAsync(() => fpBtn.Find("button").Click());
        var confirmFp = comp.FindAll("button").First(b => b.TextContent.Contains("Borrar"));
        await comp.InvokeAsync(() => confirmFp.Click());

        MediatorMock.Verify(m => m.Send(It.IsAny<DeleteDeviceUserFingerprintsCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Failure branch for DeleteFingerprints
        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteDeviceUserFingerprintsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error huellas"));
        await comp.InvokeAsync(() => comp.FindComponents<MudIconButton>().First(b => b.Instance.Icon == Icons.Material.Filled.Fingerprint).Find("button").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Borrar").Click());

        // Click DeleteUser and confirm
        var delBtn = comp.FindComponents<MudIconButton>().First(b => b.Instance.Icon == Icons.Material.Filled.Delete);
        await comp.InvokeAsync(() => delBtn.Find("button").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Eliminar").Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<DeleteDeviceUserCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Failure branch for DeleteUser
        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteDeviceUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error eliminar"));
        await comp.InvokeAsync(() => comp.FindComponents<MudIconButton>().First(b => b.Instance.Icon == Icons.Material.Filled.Delete).Find("button").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Eliminar").Click());

        // Failure branch for LoadUsers
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDeviceUsersQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<DeviceUserDto>>.Failure("Error usuarios"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Cargar Usuarios")).Click());
    }

    [Fact]
    public async Task DeviceDetailsDialog_RemoteConfigTab_ExecutesAllActions()
    {
        var device = CreateFullDevice(DeviceBrand.ZKTeco, DeviceDownloadMethod.Adms, "En Línea", "att");

        MediatorMock.Setup(m => m.Send(It.IsAny<SetDeviceTimeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<QueryDeviceOptionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<ClearDeviceLogsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<ResetDeviceToFactoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<DeviceDetailsDialog> { { x => x.Device, device } };
        await comp.InvokeAsync(() => dialogService.ShowAsync<DeviceDetailsDialog>("Detalles", parameters));

        // Switch to Configuración Remota tab
        var remoteTab = comp.FindAll(".mud-tab").First(t => t.TextContent.Contains("Configuración Remota"));
        await comp.InvokeAsync(() => remoteTab.Click());

        comp.Markup.Should().Contain("Parámetros ADMS");
        comp.Markup.Should().Contain("Zona del reloj:");

        // SyncTime success & failure
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Sincronizar Hora")).Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<SetDeviceTimeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error hora"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Sincronizar Hora")).Click());

        // QueryOptions success & failure
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Consultar Opciones")).Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<QueryDeviceOptionsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error opciones"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Consultar Opciones")).Click());

        // ClearLogs without range (success)
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Borrar Logs").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Sí, Borrar Logs")).Click());

        // ClearLogs with date range (failure)
        var picker = comp.FindComponent<MudDateRangePicker>();
        await comp.InvokeAsync(() => picker.Instance.DateRangeChanged.InvokeAsync(new DateRange(DateTime.Today.AddDays(-5), DateTime.Today)));
        MediatorMock.Setup(m => m.Send(It.IsAny<ClearDeviceLogsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error logs"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Borrar Logs").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Sí, Borrar Logs")).Click());

        // FactoryReset success & failure
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Restablecer Datos")).Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("SÍ, BORRAR TODO")).Click());

        MediatorMock.Setup(m => m.Send(It.IsAny<ResetDeviceToFactoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error reset"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Restablecer Datos")).Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("SÍ, BORRAR TODO")).Click());

        MediatorMock.Verify(m => m.Send(It.IsAny<SetDeviceTimeCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        MediatorMock.Verify(m => m.Send(It.IsAny<QueryDeviceOptionsCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        MediatorMock.Verify(m => m.Send(It.IsAny<ClearDeviceLogsCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        MediatorMock.Verify(m => m.Send(It.IsAny<ResetDeviceToFactoryCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
}
