using AttendanceSystem.Application.DTOs;
using AttendanceSystem.ZKTeco.Adapters;
using AttendanceSystem.ZKTeco.Realtime;
using AttendanceSystem.ZKTeco.UnitTests.Helpers;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.ZKTeco.UnitTests.Adapters;

public class ZKTecoDeviceClientTests
{
    private readonly Mock<ILogger<ZKTecoDeviceClient>> _logger = new();

    private (ZKTecoDeviceClient client, FakeZkemKeeperSdk sdk) CreateClient()
    {
        var sdk = new FakeZkemKeeperSdk();
        var client = new ZKTecoDeviceClient(_logger.Object, () => sdk);
        return (client, sdk);
    }

    [Fact]
    public void Constructor_ThrowsInvalidOperationException_WhenSdkFactoryFails()
    {
        var act = () => new ZKTecoDeviceClient(_logger.Object, () => throw new Exception("COM not registered"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*No se pudo inicializar el SDK*");
    }

    [Fact]
    public async Task ConnectAndDisconnect_UpdatesIsConnected()
    {
        var (client, sdk) = CreateClient();
        sdk.SysOptions["~ZKFPVersion"] = "10";

        (await client.ConnectAsync("192.168.1.10", 4370)).Should().BeTrue();
        client.IsConnected.Should().BeTrue();

        await client.DisconnectAsync();
        client.IsConnected.Should().BeFalse();
        sdk.DisconnectCalls.Should().Be(1);
    }

    [Fact]
    public async Task ConnectAsync_ReturnsFalse_WhenSdkFails()
    {
        var (client, sdk) = CreateClient();
        sdk.ConnectResult = false;
        sdk.LastError = -100;

        (await client.ConnectAsync("192.168.1.10", 4370)).Should().BeFalse();
        client.IsConnected.Should().BeFalse();
    }

    [Fact]
    public async Task Operations_ThrowWhenNotConnected()
    {
        var (client, _) = CreateClient();
        await FluentActions.Invoking(() => client.GetAttendanceLogsAsync("d1", null)).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.ClearLogsAsync("d1", DateTime.Now, DateTime.Now)).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.EnableRealtimeEventsAsync()).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.GetDeviceInfoAsync()).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.GetAllUsersAsync()).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.DeleteUserAsync("1")).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.DeleteUserFingerprintsAsync("1")).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.ResetToFactorySettingsAsync()).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.SetDeviceTimeAsync(DateTime.Now)).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.GetDeviceTimeAsync()).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.SetUserAsync(new DeviceUserDto("1", "A", "", 0, true))).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => client.GetUserAsync("1")).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetAttendanceLogsAsync_FiltersByDateRange_AndHandlesEmptyAndFailure()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        sdk.Logs.Enqueue(("1", 1, 0, 2026, 5, 1, 8, 0, 0, 0));
        sdk.Logs.Enqueue(("2", 1, 1, 2026, 5, 5, 17, 0, 0, 3));
        sdk.Logs.Enqueue(("3", 1, 0, 2026, 5, 10, 9, 0, 0, 0));

        var res = await client.GetAttendanceLogsAsync(
            "d1",
            new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Unspecified),
            new DateTime(2026, 5, 9, 23, 59, 59, DateTimeKind.Unspecified));

        res.IsSuccess.Should().BeTrue();
        res.Status.Should().Be(DeviceReadStatus.SuccessWithData);
        res.TotalRecordsOnDevice.Should().Be(3);
        res.Records.Should().ContainSingle(r => r.UserId == "2" && r.WorkCode == 3);

        // Empty result with UTC dates
        var empty = await client.GetAttendanceLogsAsync("d1", DateTime.UtcNow.AddDays(-1), DateTime.UtcNow);
        empty.Status.Should().Be(DeviceReadStatus.SuccessEmpty);

        // Failure
        sdk.ReadAllGLogResult = false;
        var fail = await client.GetAttendanceLogsAsync("d1", null);
        fail.Status.Should().Be(DeviceReadStatus.Failed);
    }

    [Fact]
    public async Task ClearLogsAsync_RequiresBoundedDates_AndHandlesSuccessAndFailure()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        await FluentActions.Invoking(() => client.ClearLogsAsync("d1", null, null))
            .Should().ThrowAsync<ArgumentException>();

        (await client.ClearLogsAsync("d1", new DateTime(2026, 1, 1), new DateTime(2026, 1, 2))).Should().BeTrue();
        sdk.RefreshDataCalls.Should().Be(1);

        sdk.DeleteAttlogResult = false;
        (await client.ClearLogsAsync("d1", new DateTime(2026, 1, 1), null)).Should().BeFalse();
    }

    [Fact]
    public async Task EnableRealtimeEventsAsync_ReceivesPunches_AndHandlesInvalidDateAndRegFailure()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        RealtimePunch? received = null;
        client.PunchReceived += (_, p) => received = p;

        (await client.EnableRealtimeEventsAsync()).Should().BeTrue();

        sdk.RaisePunch("42", 0, 1, 15, 2026, 6, 10, 9, 15, 30, 0);
        received.Should().NotBeNull();
        received!.UserId.Should().Be("42");
        received.VerifyMethod.Should().Be(15);

        // Invalid date does not throw
        sdk.RaisePunch("42", 0, 1, 15, 2026, 99, 99, 0, 0, 0, 0);

        // Handler exception does not propagate
        client.PunchReceived += (_, _) => throw new Exception("subscriber error");
        sdk.RaisePunch("42", 1, 0, 1, 2026, 6, 10, 9, 16, 0, 0);

        sdk.RegEventResult = false;
        (await client.EnableRealtimeEventsAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task GetDeviceInfoAsync_UsesDeviceStatusAndSysOptionFallbacks()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        // Counts > 0, capacities = 0 -> triggers Priority 2 SysOption fallbacks (scaled x100 / x10000)
        sdk.DeviceStatus[2] = 50;  // users
        sdk.DeviceStatus[3] = 20;  // fps
        sdk.DeviceStatus[21] = 5;  // faces
        sdk.DeviceStatus[1] = 120; // legacy records (status 6 = 0)
        sdk.SysOptions["~MaxUserCount"] = "30\0";
        sdk.SysOptions["~MaxAttLogCount"] = "10\0";
        sdk.SysOptions["~MaxFaceCount"] = "15\0";
        sdk.SysOptions["~MaxFingerCount"] = "30\0";
        sdk.ThrowOnGetSdkVersion = true;
        sdk.SysOptions["~SDKVersion"] = "6.3.1-fallback";
        sdk.SysOptions["~PushVersion"] = "2.4.1";
        sdk.SysOptions["~MAC"] = "AA:BB:CC:DD:EE:FF";
        sdk.SysOptions["~DeviceName"] = "iClock980";

        var info = await client.GetDeviceInfoAsync();

        info.Should().NotBeNull();
        info!.SerialNumber.Should().Be("SN-TEST-001");
        info.UserCount.Should().Be(50);
        info.UserCapacity.Should().Be(3000);
        info.AttendanceRecordCount.Should().Be(120);
        info.AttendanceRecordCapacity.Should().Be(100000);
        info.FaceCapacity.Should().Be(1500);
        info.FingerprintCapacity.Should().Be(3000);
        info.SdkVersion.Should().Be("6.3.1-fallback");
        info.PushVersion.Should().Be("2.4.1");
        info.MacAddress.Should().Be("AA:BB:CC:DD:EE:FF");
        info.DeviceName.Should().Be("iClock980");
    }

    [Fact]
    public async Task GetAllUsersAndGetUser_MapsBiometricsAndFallbacks()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        sdk.Users.Enqueue(("101", "Maria", "1234", 0, true, "CARD-1", new Dictionary<int, string> { [0] = "FP0", [1] = "FP1" }, "FACE-DATA"));
        var all = await client.GetAllUsersAsync();
        all.Should().ContainSingle();
        all[0].UserId.Should().Be("101");
        all[0].CardNumber.Should().Be("CARD-1");
        all[0].Fingerprints.Should().HaveCount(2);
        all[0].FaceTemplate.Should().Be("FACE-DATA");

        // GetUserAsync: primary GetUserTmpExStr
        var u1 = await client.GetUserAsync("101");
        u1.Should().NotBeNull();
        u1!.Fingerprints.Should().HaveCount(2);

        // Fallback to SSR_GetUserTmpStr
        sdk.GetUserTmpExStrResult = false;
        var u2 = await client.GetUserAsync("101");
        u2!.Fingerprints.Should().HaveCount(2);

        // Fallback to legacy GetUserTmpStr
        sdk.SsrGetUserTmpStrResult = false;
        var u3 = await client.GetUserAsync("101");
        u3!.Fingerprints.Should().HaveCount(2);

        // Not found
        (await client.GetUserAsync("999")).Should().BeNull();
    }

    [Fact]
    public async Task SetUserAsync_HandlesModernFallbacksFailureAndException()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        var dto = new DeviceUserDto("101", "José Pérez", "123", 0, true, "CARD1",
            new List<DeviceFingerprintDto> { new(0, "FP0") }, "FACE1");

        // Modern path
        (await client.SetUserAsync(dto)).Should().BeTrue();

        // Fallback to legacy SetUserInfo + legacy fingerprint
        sdk.SsrSetUserInfoResult = false;
        sdk.SetUserTmpExStrResult = false;
        sdk.SsrSetUserTmpStrResult = false;
        (await client.SetUserAsync(dto)).Should().BeTrue();

        // Both SetUserInfo fail -> returns false
        sdk.LegacySetUserInfoResult = false;
        (await client.SetUserAsync(dto)).Should().BeFalse();

        // Exception inside batch
        sdk.ThrowOnSetUser = true;
        (await client.SetUserAsync(dto)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteUser_DeleteFingerprints_Reset_AndTimeMethods()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);

        (await client.DeleteUserAsync("101")).Should().BeTrue();
        (await client.DeleteUserFingerprintsAsync("101")).Should().BeTrue();

        // Fallback deleting fingers one by one (including exception on single finger)
        sdk.DeleteEnrollData12Result = false;
        sdk.ThrowOnSingleFingerDelete = true;
        (await client.DeleteUserFingerprintsAsync("101")).Should().BeTrue();

        (await client.ResetToFactorySettingsAsync()).Should().BeTrue();

        // SetDeviceTime
        (await client.SetDeviceTimeAsync(new DateTime(2026, 6, 15, 10, 30, 0))).Should().BeTrue();
        sdk.ThrowOnSetDeviceTime2 = true;
        (await client.SetDeviceTimeAsync(new DateTime(2026, 6, 15, 10, 30, 0))).Should().BeFalse();

        // GetDeviceTime valid, invalid date, and SDK false
        (await client.GetDeviceTimeAsync()).Should().Be(new DateTime(2026, 6, 15, 10, 30, 0, DateTimeKind.Unspecified));
        sdk.DeviceTime = (2026, 99, 99, 0, 0, 0);
        (await client.GetDeviceTimeAsync()).Should().BeNull();
        sdk.GetDeviceTimeResult = false;
        (await client.GetDeviceTimeAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Dispose_DisconnectsUnsubscribesAndReleasesCom_SafelyAndIdempotently()
    {
        var (client, sdk) = CreateClient();
        await client.ConnectAsync("192.168.1.10", 4370);
        await client.EnableRealtimeEventsAsync();
        sdk.ThrowOnDisconnect = true;
        sdk.ThrowOnRelease = true;

        client.Dispose();
        client.Dispose(); // idempotent

        sdk.DisconnectCalls.Should().Be(1);
        sdk.ReleaseCalls.Should().Be(1);
    }
}
