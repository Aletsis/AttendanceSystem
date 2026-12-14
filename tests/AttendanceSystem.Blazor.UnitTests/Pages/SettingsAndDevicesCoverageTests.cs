using System.Reflection;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.CloudSync.Commands.SyncCloudLogs;
using AttendanceSystem.Application.Features.CloudSync.Commands.TestCloudConnection;
using AttendanceSystem.Application.Features.Configuration.Commands.UpdateSystemConfiguration;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Application.Features.Devices.Commands.CreateDevice;
using AttendanceSystem.Application.Features.Devices.Commands.ImportUsersFromDevice;
using AttendanceSystem.Application.Features.Devices.Commands.RefreshDeviceInfo;
using AttendanceSystem.Application.Features.Devices.Commands.UpdateDevice;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class SettingsAndDevicesCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public SettingsAndDevicesCoverageTests()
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
    public async Task SettingsPage_LoadSaveUploadCloudAndEmail_CoversAllBranches()
    {
        var config = new SystemConfigurationDto
        {
            CompanyName = "Acme Corp",
            LateToleranceMinutes = TimeSpan.FromMinutes(10),
            StandardWorkHours = TimeSpan.FromHours(8),
            CloudDbConnectionString = "postgres://admin:secret@cloud.db:5433/attdb?sslmode=require",
            IsCloudSyncEnabled = true
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(config));

        var cut = RenderComponent<Settings>();
        cut.Markup.Should().Contain("Configuración del Sistema");

        // UploadLogo: >2MB, valid, exception
        var bigFile = new Mock<IBrowserFile>();
        bigFile.Setup(f => f.Size).Returns(3_000_000);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadLogo", bigFile.Object));

        var okFile = new Mock<IBrowserFile>();
        okFile.Setup(f => f.Size).Returns(100);
        okFile.Setup(f => f.OpenReadStream(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(() => new MemoryStream(Encoding.UTF8.GetBytes("png")));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadLogo", okFile.Object));

        var errFile = new Mock<IBrowserFile>();
        errFile.Setup(f => f.Size).Returns(100);
        errFile.Setup(f => f.OpenReadStream(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Throws(new Exception("stream fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadLogo", errFile.Object));

        // ImportConnectionString: empty, postgres without password, npgsql key=value, invalid
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ImportConnectionString"));

        var rawField = typeof(Settings).GetField("_rawConnectionStringToImport", BindingFlags.Instance | BindingFlags.NonPublic)!;
        rawField.SetValue(cut.Instance, "postgresql://onlyuser@host.local/db?ssl=true");
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ImportConnectionString"));

        rawField.SetValue(cut.Instance, "Host=localhost;Port=5432;Database=att;Username=pg;Password=pw;SSL Mode=Require");
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ImportConnectionString"));

        rawField.SetValue(cut.Instance, "postgres://:::invalid");
        await cut.InvokeAsync(() => InvokePrivate(cut.Instance, "ImportConnectionString"));

        // SaveSettings unchanged: success, failure, exception
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveSettings"));

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("invalid config"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveSettings"));

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB crash"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveSettings"));

        // SaveSettings with changed calculation setting -> EffectiveDateDialog cancel & ok
        typeof(Settings).GetField("_doubleTapMinutes", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, 25);
        _dialogMock.Setup(d => d.ShowAsync<EffectiveDateDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Cancel()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveSettings"));

        _dialogMock.Setup(d => d.ShowAsync<EffectiveDateDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(DateTime.Today)));
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveSettings"));

        // TestCloudConnection: success, failure, exception
        MediatorMock.Setup(m => m.Send(It.IsAny<TestCloudConnectionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Success(true));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "TestCloudConnection"));
        MediatorMock.Setup(m => m.Send(It.IsAny<TestCloudConnectionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<bool>.Failure("timeout"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "TestCloudConnection"));
        MediatorMock.Setup(m => m.Send(It.IsAny<TestCloudConnectionCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("net err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "TestCloudConnection"));

        // SyncCloudNow: success, failure, exception
        MediatorMock.Setup(m => m.Send(It.IsAny<SyncCloudLogsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncCloudLogsResultDto>.Success(new SyncCloudLogsResultDto(5, 3)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncCloudNow"));
        MediatorMock.Setup(m => m.Send(It.IsAny<SyncCloudLogsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SyncCloudLogsResultDto>.Failure("sync fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncCloudNow"));
        MediatorMock.Setup(m => m.Send(It.IsAny<SyncCloudLogsCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("sync crash"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncCloudNow"));

        // SendTestEmail: success & exception
        EmailServiceMock.Setup(e => e.SendAlertAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<AlertLevel>()))
            .Returns(Task.CompletedTask);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SendTestEmail"));
        EmailServiceMock.Setup(e => e.SendAlertAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<AlertLevel>()))
            .ThrowsAsync(new Exception("smtp fail"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SendTestEmail"));

        // LoadSettings failure & exception
        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Failure("not found"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadSettings"));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("load crash"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "LoadSettings"));
    }

    [Fact]
    public async Task DevicesPage_CrudDiscoverySyncRefreshAndHelpers_CoversAllBranches()
    {
        var devId = Guid.NewGuid().ToString();
        var dev1 = new DeviceDto
        {
            DeviceId = devId,
            Name = "Reloj Entrada",
            IpAddress = "192.168.1.50",
            Port = 4370,
            Location = "Recepción",
            Status = "Online",
            DownloadMethod = DeviceDownloadMethod.Adms,
            SerialNumber = "SN001",
            UserCount = 50,
            UserCapacity = 100,
            FingerprintCount = 80,
            FingerprintCapacity = 100,
            AttendanceRecordCount = 95,
            AttendanceRecordCapacity = 100,
            LastDownloadAt = DateTime.UtcNow.AddMinutes(-5)
        };
        var dev2 = new DeviceDto
        {
            DeviceId = Guid.NewGuid().ToString(),
            Name = "Reloj Almacén",
            IpAddress = "192.168.1.51",
            Port = 4370,
            Status = "Offline",
            LastDownloadAt = DateTime.UtcNow.AddDays(-2)
        };

        SenderMock.Setup(s => s.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(new List<DeviceDto> { dev1, dev2 }));

        var cut = RenderComponent<Devices>();
        cut.Markup.Should().Contain("Reloj Entrada");

        // FilterFunc
        var searchField = typeof(Devices).GetField("_searchString", BindingFlags.Instance | BindingFlags.NonPublic)!;
        InvokePrivate(cut.Instance, "FilterFunc", dev1).Should().Be(true);
        searchField.SetValue(cut.Instance, "Entrada");
        InvokePrivate(cut.Instance, "FilterFunc", dev1).Should().Be(true);
        searchField.SetValue(cut.Instance, "192.168.1.50");
        InvokePrivate(cut.Instance, "FilterFunc", dev1).Should().Be(true);
        searchField.SetValue(cut.Instance, "Recepción");
        InvokePrivate(cut.Instance, "FilterFunc", dev1).Should().Be(true);
        searchField.SetValue(cut.Instance, "NoMatch");
        InvokePrivate(cut.Instance, "FilterFunc", dev1).Should().Be(false);

        // StatusColor, RelativeTime, Percentage, UsageColor
        InvokePrivate(cut.Instance, "GetStatusColor", "Online").Should().Be(Color.Success);
        InvokePrivate(cut.Instance, "GetStatusColor", "Offline").Should().Be(Color.Dark);
        InvokePrivate(cut.Instance, "GetStatusColor", "Disconnected").Should().Be(Color.Error);
        InvokePrivate(cut.Instance, "GetStatusColor", "Error").Should().Be(Color.Error);
        InvokePrivate(cut.Instance, "GetStatusColor", "Other").Should().Be(Color.Default);

        InvokePrivate(cut.Instance, "GetRelativeTime", DateTime.UtcNow.AddSeconds(-3));
        InvokePrivate(cut.Instance, "GetRelativeTime", DateTime.UtcNow.AddSeconds(-30));
        InvokePrivate(cut.Instance, "GetRelativeTime", DateTime.UtcNow.AddMinutes(-15));
        InvokePrivate(cut.Instance, "GetRelativeTime", DateTime.UtcNow.AddHours(-5));
        InvokePrivate(cut.Instance, "GetRelativeTime", DateTime.UtcNow.AddDays(-3));

        InvokePrivate(cut.Instance, "GetUsageColor", (int?)null, (int?)100).Should().Be(Color.Success);
        InvokePrivate(cut.Instance, "GetUsageColor", (int?)80, (int?)100).Should().Be(Color.Warning);
        InvokePrivate(cut.Instance, "GetUsageColor", (int?)95, (int?)100).Should().Be(Color.Error);

        // SyncEmployees: success, failure, exception
        _dialogMock.Setup(d => d.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(true);
        SenderMock.Setup(s => s.Send(It.IsAny<ImportUsersFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(12));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncEmployees", dev1));
        SenderMock.Setup(s => s.Send(It.IsAny<ImportUsersFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Failure("offline"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncEmployees", dev1));
        SenderMock.Setup(s => s.Send(It.IsAny<ImportUsersFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("timeout"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SyncEmployees", dev1));

        // OpenSendBranchDialog -> triggers RefreshDevice (success, failure, exception)
        _dialogMock.Setup(d => d.ShowAsync<SendBranchEmployeesToDeviceDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        SenderMock.Setup(s => s.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenSendBranchDialog", dev1));

        SenderMock.Setup(s => s.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("unreachable"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "RefreshDevice", dev1));
        SenderMock.Setup(s => s.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("socket err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "RefreshDevice", dev1));

        // OpenCreateDialog: success & failure
        var createCmd = new CreateDeviceCommand("Nuevo", "10.0.0.1", 4370, "Planta", DeviceBrand.ZKTeco, false, DeviceDownloadMethod.Sdk);
        _dialogMock.Setup(d => d.ShowAsync<DeviceDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(createCmd)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.Parse(devId)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("dup ip"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenCreateDialog"));

        // OpenDiscoveryDialog -> opens DeviceDialog -> success & failure
        var discovered = new DiscoveredDeviceDto("10.0.0.2", "00:11:22:33:44:55", "ZK-1", "SN99", "ZKTeco", 4370);
        _dialogMock.Setup(d => d.ShowAsync<DeviceDiscoveryDialog>(It.IsAny<string>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(discovered)));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.Parse(devId)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenDiscoveryDialog"));
        SenderMock.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenDiscoveryDialog"));

        // OpenEditDialog: success & failure
        var updateCmd = new UpdateDeviceCommand(Guid.Parse(devId), "Reloj Entrada", "192.168.1.50", 4370, "Recepción", DeviceBrand.ZKTeco, false, DeviceDownloadMethod.Adms, "SN001");
        _dialogMock.Setup(d => d.ShowAsync<DeviceDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(updateCmd)));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", dev1));
        SenderMock.Setup(s => s.Send(updateCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenEditDialog", dev1));

        // OpenDetailsDialog
        _dialogMock.Setup(d => d.ShowAsync<DeviceDetailsDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenDetailsDialog", dev1));

        await cut.Instance.DisposeAsync();
    }
}
