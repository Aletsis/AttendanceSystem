using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.ZKTeco.Adapters;
using AttendanceSystem.ZKTeco.Grpc;
using AttendanceSystem.ZKTeco.Realtime;
using AttendanceSystem.ZKTeco.Service.Services;
using AttendanceSystem.ZKTeco.Service.UnitTests.Helpers;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AttendanceSystem.ZKTeco.Service.UnitTests.Services;

public class ZKTecoGrpcServiceTests
{
    private readonly Mock<ILogger<ZKTecoGrpcService>> _logger = new();
    private readonly Mock<IZKTecoSessionManager> _sessionManager = new();
    private readonly Mock<IDeviceDiscoveryService> _discoveryService = new();
    private readonly Mock<IDeviceClient> _deviceClient = new();
    private readonly ZKTecoRealtimeChannel _realtimeChannel;
    private readonly ZKTecoGrpcService _service;

    public ZKTecoGrpcServiceTests()
    {
        _realtimeChannel = new ZKTecoRealtimeChannel(
            Options.Create(new ZKTecoRealtimeOptions { ChannelCapacity = 16 }),
            Mock.Of<ILogger<ZKTecoRealtimeChannel>>());
        _service = new ZKTecoGrpcService(_logger.Object, _sessionManager.Object, _discoveryService.Object, _realtimeChannel);
    }

    private static TestServerCallContext CreateContext(string? sessionId = "sess-1", CancellationToken ct = default)
    {
        var headers = new Metadata();
        if (sessionId != null)
            headers.Add("x-session-id", sessionId);
        return new TestServerCallContext(requestHeaders: headers, cancellationToken: ct);
    }

    [Fact]
    public async Task ConnectDevice_ReturnsSuccessWithSerialNumber()
    {
        _sessionManager.Setup(s => s.ConnectSessionAsync("sess-1", "192.168.1.10", 4370, 15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceInfoDto("SN123", "iClock", "6.60", "ZMM", 10, 5, 1, 100, 1000, 500, 50, 50000));

        var resp = await _service.ConnectDevice(
            new ConnectDeviceRequest { IpAddress = "192.168.1.10", Port = 4370, TimeoutSeconds = 15 },
            CreateContext());

        resp.Success.Should().BeTrue();
        resp.DeviceSerialNumber.Should().Be("SN123");
    }

    [Fact]
    public async Task ConnectDevice_UsesDefaultSessionAndTimeout_AndHandlesNullInfo()
    {
        _sessionManager.Setup(s => s.ConnectSessionAsync("default-session", "10.0.0.1", 4370, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((DeviceInfoDto?)null);

        var resp = await _service.ConnectDevice(
            new ConnectDeviceRequest { IpAddress = "10.0.0.1", Port = 4370, TimeoutSeconds = 0 },
            CreateContext(sessionId: null));

        resp.Success.Should().BeTrue();
        resp.DeviceSerialNumber.Should().Be("UNKNOWN");
    }

    [Fact]
    public async Task ConnectDevice_ReturnsFailureOnException()
    {
        _sessionManager.Setup(s => s.ConnectSessionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("unreachable"));

        var resp = await _service.ConnectDevice(
            new ConnectDeviceRequest { IpAddress = "10.0.0.1", Port = 4370 },
            CreateContext());

        resp.Success.Should().BeFalse();
        resp.Message.Should().Contain("unreachable");
    }

    [Fact]
    public async Task GetAttendanceLogs_ReturnsMappedRecords()
    {
        var lease = new Mock<IDeviceSessionLease>();
        lease.SetupGet(l => l.Client).Returns(_deviceClient.Object);
        lease.Setup(l => l.DisposeAsync()).Returns(ValueTask.CompletedTask);
        _sessionManager.Setup(s => s.AcquireSessionLeaseAsync("sess-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(lease.Object);

        var checkTime = new DateTime(2026, 5, 1, 8, 30, 0, DateTimeKind.Unspecified);
        var records = new List<RawAttendanceRecord>
        {
            new("101", checkTime, 1, 0, 2)
        };
        _deviceClient.Setup(c => c.GetAttendanceLogsAsync("dev-1", It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DeviceLogsResult.Success(records, 1));

        var resp = await _service.GetAttendanceLogs(
            new GetAttendanceLogsRequest
            {
                DeviceId = "dev-1",
                FromDate = "2026-05-01T00:00:00",
                ToDate = "2026-05-02T00:00:00"
            },
            CreateContext());

        resp.Success.Should().BeTrue();
        resp.TotalCount.Should().Be(1);
        resp.Records.Should().HaveCount(1);
        resp.Records[0].UserId.Should().Be("101");
        resp.Records[0].VerifyMode.Should().Be(1);
        resp.Records[0].WorkCode.Should().Be(2);
    }

    [Fact]
    public async Task GetAttendanceLogs_ReturnsFailedStatusOnException()
    {
        _sessionManager.Setup(s => s.AcquireSessionLeaseAsync("sess-1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("no session"));

        var resp = await _service.GetAttendanceLogs(new GetAttendanceLogsRequest { DeviceId = "dev-1" }, CreateContext());

        resp.Success.Should().BeFalse();
        resp.ReadStatus.Should().Be((int)DeviceReadStatus.Failed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClearDeviceLogs_ReturnsClientResult(bool cleared)
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.ClearLogsAsync("dev-1", It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(cleared);

        var resp = await _service.ClearDeviceLogs(
            new ClearDeviceLogsRequest { DeviceId = "dev-1", FromDate = "2026-01-01T00:00:00", ToDate = "2026-01-02T00:00:00" },
            CreateContext());

        resp.Success.Should().Be(cleared);
    }

    [Fact]
    public async Task ClearDeviceLogs_ReturnsFailureOnException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ThrowsAsync(new Exception("err"));
        var resp = await _service.ClearDeviceLogs(new ClearDeviceLogsRequest { DeviceId = "dev-1" }, CreateContext());
        resp.Success.Should().BeFalse();
    }

    [Fact]
    public async Task DisconnectDevice_SuccessAndException()
    {
        _sessionManager.Setup(s => s.DisconnectSessionAsync("sess-1", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var ok = await _service.DisconnectDevice(new DisconnectDeviceRequest(), CreateContext());
        ok.Success.Should().BeTrue();

        _sessionManager.Setup(s => s.DisconnectSessionAsync("sess-2", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("fail"));
        var err = await _service.DisconnectDevice(new DisconnectDeviceRequest(), CreateContext("sess-2"));
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task GetDeviceInfo_HandlesSuccessNullAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeviceInfoDto("SN1", "Dev1", "1.0", "P", 1, 2, 3, 4, 5, 6, 7, 8, "Push", "Sdk", "AA:BB"));

        var ok = await _service.GetDeviceInfo(new GetDeviceInfoRequest(), CreateContext());
        ok.Success.Should().BeTrue();
        ok.DeviceInfo.SerialNumber.Should().Be("SN1");
        ok.DeviceInfo.MacAddress.Should().Be("AA:BB");

        _deviceClient.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DeviceInfoDto?)null);
        var empty = await _service.GetDeviceInfo(new GetDeviceInfoRequest(), CreateContext());
        empty.Success.Should().BeFalse();

        _sessionManager.Setup(s => s.GetSessionAsync("sess-err")).ThrowsAsync(new Exception("boom"));
        var err = await _service.GetDeviceInfo(new GetDeviceInfoRequest(), CreateContext("sess-err"));
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteEmployee_HandlesTrueFalseAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await _service.DeleteEmployee(new DeleteEmployeeRequest { DeviceId = "d1", EmployeeId = "10" }, CreateContext())).Success.Should().BeTrue();

        _deviceClient.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await _service.DeleteEmployee(new DeleteEmployeeRequest { DeviceId = "d1", EmployeeId = "10" }, CreateContext())).Success.Should().BeFalse();

        _deviceClient.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.DeleteEmployee(new DeleteEmployeeRequest { DeviceId = "d1", EmployeeId = "10" }, CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task GetEmployee_HandlesSuccessNotFoundAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        var dto = new DeviceUserDto("10", "Ana", "1234", 0, true, "CARD1",
            new List<DeviceFingerprintDto> { new(0, "FP0") }, "FACE1", "PHOTO1");
        _deviceClient.Setup(c => c.GetUserAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(dto);

        var ok = await _service.GetEmployee(new GetEmployeeRequest { DeviceId = "d1", EmployeeId = "10" }, CreateContext());
        ok.Success.Should().BeTrue();
        ok.Employee.Name.Should().Be("Ana");
        ok.Employee.Fingerprints.Should().HaveCount(1);

        _deviceClient.Setup(c => c.GetUserAsync("99", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceUserDto?)null);
        var notFound = await _service.GetEmployee(new GetEmployeeRequest { DeviceId = "d1", EmployeeId = "99" }, CreateContext());
        notFound.Success.Should().BeFalse();

        _deviceClient.Setup(c => c.GetUserAsync("err", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        var err = await _service.GetEmployee(new GetEmployeeRequest { DeviceId = "d1", EmployeeId = "err" }, CreateContext());
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task GetAllUsers_HandlesSuccessAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DeviceUserDto>
            {
                new("1", "User1", "", 0, true, null, new List<DeviceFingerprintDto> { new(1, "T1") })
            });

        var ok = await _service.GetAllUsers(new GetAllUsersRequest { DeviceId = "d1" }, CreateContext());
        ok.Success.Should().BeTrue();
        ok.Users.Should().HaveCount(1);
        ok.Users[0].Fingerprints.Should().HaveCount(1);

        _deviceClient.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        var err = await _service.GetAllUsers(new GetAllUsersRequest { DeviceId = "d1" }, CreateContext());
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteUserFingerprints_HandlesTrueFalseAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.DeleteUserFingerprintsAsync("1", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await _service.DeleteUserFingerprints(new DeleteUserFingerprintsRequest { DeviceId = "d1", UserId = "1" }, CreateContext())).Success.Should().BeTrue();

        _deviceClient.Setup(c => c.DeleteUserFingerprintsAsync("1", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await _service.DeleteUserFingerprints(new DeleteUserFingerprintsRequest { DeviceId = "d1", UserId = "1" }, CreateContext())).Success.Should().BeFalse();

        _deviceClient.Setup(c => c.DeleteUserFingerprintsAsync("1", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.DeleteUserFingerprints(new DeleteUserFingerprintsRequest { DeviceId = "d1", UserId = "1" }, CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task ResetToFactorySettings_HandlesTrueFalseAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await _service.ResetToFactorySettings(new ResetToFactorySettingsRequest { DeviceId = "d1" }, CreateContext())).Success.Should().BeTrue();

        _deviceClient.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await _service.ResetToFactorySettings(new ResetToFactorySettingsRequest { DeviceId = "d1" }, CreateContext())).Success.Should().BeFalse();

        _deviceClient.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.ResetToFactorySettings(new ResetToFactorySettingsRequest { DeviceId = "d1" }, CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task GetDeviceTime_HandlesValueNullAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.GetDeviceTimeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new DateTime(2026, 6, 15, 14, 20, 0));
        var ok = await _service.GetDeviceTime(new GetDeviceTimeRequest(), CreateContext());
        ok.Success.Should().BeTrue();
        ok.DateTime.Should().Be("2026-06-15T14:20:00");

        _deviceClient.Setup(c => c.GetDeviceTimeAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTime?)null);
        (await _service.GetDeviceTime(new GetDeviceTimeRequest(), CreateContext())).Success.Should().BeFalse();

        _deviceClient.Setup(c => c.GetDeviceTimeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.GetDeviceTime(new GetDeviceTimeRequest(), CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task SetDeviceTime_HandlesInvalidDateValidDateAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);

        var invalid = await _service.SetDeviceTime(new SetDeviceTimeRequest { DeviceId = "d1", DateTime = "not-a-date" }, CreateContext());
        invalid.Success.Should().BeFalse();
        invalid.Message.Should().Contain("inválido");

        _deviceClient.Setup(c => c.SetDeviceTimeAsync(It.Is<DateTime>(d => d.Kind == DateTimeKind.Unspecified), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var ok = await _service.SetDeviceTime(new SetDeviceTimeRequest { DeviceId = "d1", DateTime = "2026-06-15T14:20:00" }, CreateContext());
        ok.Success.Should().BeTrue();

        _deviceClient.Setup(c => c.SetDeviceTimeAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.SetDeviceTime(new SetDeviceTimeRequest { DeviceId = "d1", DateTime = "2026-06-15T14:20:00" }, CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task RegisterEmployee_HandlesSuccessFailureAndException()
    {
        _sessionManager.Setup(s => s.GetSessionAsync("sess-1")).ReturnsAsync(_deviceClient.Object);
        _deviceClient.Setup(c => c.SetUserAsync(It.IsAny<DeviceUserDto>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var req = new RegisterEmployeeRequest
        {
            DeviceId = "d1",
            EmployeeId = "10",
            Name = "Luis",
            Password = "123",
            Privilege = 0,
            Enabled = true,
            CardNumber = "C1",
            FaceTemplate = "F1",
            Photo = "P1"
        };
        req.Fingerprints.Add(new UserFingerprint { FingerIndex = 2, TemplateData = "T2" });

        (await _service.RegisterEmployee(req, CreateContext())).Success.Should().BeTrue();

        _deviceClient.Setup(c => c.SetUserAsync(It.IsAny<DeviceUserDto>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await _service.RegisterEmployee(req, CreateContext())).Success.Should().BeFalse();

        _deviceClient.Setup(c => c.SetUserAsync(It.IsAny<DeviceUserDto>(), It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("e"));
        (await _service.RegisterEmployee(req, CreateContext())).Success.Should().BeFalse();
    }

    [Fact]
    public async Task DiscoverDevices_HandlesSuccessAndException()
    {
        _discoveryService.Setup(d => d.DiscoverDevicesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DiscoveredDeviceDto>
            {
                new("192.168.1.50", "SN50", "K40", "00:11:22", "6.60", 4370)
            });

        var ok = await _service.DiscoverDevices(new DiscoverDevicesRequest(), CreateContext());
        ok.Success.Should().BeTrue();
        ok.Devices.Should().HaveCount(1);
        ok.Devices[0].IpAddress.Should().Be("192.168.1.50");

        _discoveryService.Setup(d => d.DiscoverDevicesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("net"));
        var err = await _service.DiscoverDevices(new DiscoverDevicesRequest(), CreateContext());
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SetRealtimeDevices_FiltersInvalidEntriesAndHandlesException()
    {
        IReadOnlyCollection<RealtimeDeviceTarget>? captured = null;
        _sessionManager.Setup(s => s.SetRealtimeDevicesAsync(It.IsAny<IReadOnlyCollection<RealtimeDeviceTarget>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<RealtimeDeviceTarget>, CancellationToken>((t, _) => captured = t)
            .ReturnsAsync(1);

        var req = new SetRealtimeDevicesRequest();
        req.Devices.Add(new RealtimeDevice { DeviceId = "d1", IpAddress = " 192.168.1.10 ", Port = 0 });
        req.Devices.Add(new RealtimeDevice { DeviceId = "", IpAddress = "192.168.1.11", Port = 4370 });

        var ok = await _service.SetRealtimeDevices(req, CreateContext());
        ok.Success.Should().BeTrue();
        ok.ActiveCount.Should().Be(1);
        captured.Should().ContainSingle(t => t.DeviceId == "d1" && t.IpAddress == "192.168.1.10" && t.Port == 4370);

        _sessionManager.Setup(s => s.SetRealtimeDevicesAsync(It.IsAny<IReadOnlyList<RealtimeDeviceTarget>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("boom"));
        var err = await _service.SetRealtimeDevices(req, CreateContext());
        err.Success.Should().BeFalse();
    }

    [Fact]
    public async Task SubscribeRealtime_StreamsInitialStatusesAndLivePunchEvents()
    {
        using var cts = new CancellationTokenSource();
        var written = new List<RealtimeUpdate>();
        var writer = new Mock<IServerStreamWriter<RealtimeUpdate>>();
        writer.Setup(w => w.WriteAsync(It.IsAny<RealtimeUpdate>(), It.IsAny<CancellationToken>()))
            .Callback<RealtimeUpdate, CancellationToken>((u, _) =>
            {
                written.Add(u);
                if (written.Count >= 2)
                    cts.Cancel();
            })
            .Returns(Task.CompletedTask);

        _sessionManager.Setup(s => s.GetRealtimeStatuses()).Returns(new[]
        {
            new RealtimeEvent("d1", DateTime.UtcNow, Connection: new RealtimeConnectionStatus(true, DateTime.UtcNow, "ok"))
        });

        _realtimeChannel.Publish(new RealtimeEvent("d1", DateTime.UtcNow, Punch: new RealtimePunch("101", DateTime.UtcNow, 1, 0, 0)));

        await _service.SubscribeRealtime(new SubscribeRealtimeRequest(), writer.Object, CreateContext(ct: cts.Token));

        written.Should().HaveCount(2);
        written[0].Connection.Connected.Should().BeTrue();
        written[1].Punch.UserId.Should().Be("101");
    }
}
