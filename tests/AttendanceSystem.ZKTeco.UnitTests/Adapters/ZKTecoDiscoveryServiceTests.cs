using AttendanceSystem.ZKTeco.Adapters;
using AttendanceSystem.ZKTeco.UnitTests.Helpers;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.ZKTeco.UnitTests.Adapters;

public class ZKTecoDiscoveryServiceTests
{
    private readonly Mock<ILogger<ZKTecoDiscoveryService>> _logger = new();

    [Fact]
    public async Task DiscoverDevicesAsync_ParsesCompleteLineWithoutEnrichment()
    {
        var sdk = new FakeZkemKeeperSdk
        {
            SearchDeviceResult = true,
            SearchDeviceBuffer = "IP=192.168.1.201,MAC=00:17:61:11:22:33,SN=SN999,DeviceName=iClock980,Ver=6.60,Port=4375\r\n"
        };
        var svc = new ZKTecoDiscoveryService(_logger.Object, () => sdk);

        var result = await svc.DiscoverDevicesAsync();

        result.Should().ContainSingle();
        var d = result[0];
        d.IpAddress.Should().Be("192.168.1.201");
        d.SerialNumber.Should().Be("SN999");
        d.DeviceName.Should().Be("iClock980");
        d.MacAddress.Should().Be("00:17:61:11:22:33");
        d.FirmwareVersion.Should().Be("6.60");
        d.Port.Should().Be(4375);
        sdk.ReleaseCalls.Should().Be(1);
    }

    [Fact]
    public async Task DiscoverDevicesAsync_EnrichesMissingSnAndName_FromDeviceConnection()
    {
        var callIndex = 0;
        var searchSdk = new FakeZkemKeeperSdk
        {
            SearchDeviceResult = true,
            SearchDeviceBuffer = "MAC=00:17:61:AA:BB:CC;IPAddress=192.168.1.50;DeviceName=null\n" +
                                 "~IPAddress=192.168.1.51 ~SN=null\n" +
                                 "InvalidLineWithoutIpOrMac\n"
        };
        var enrichSdk1 = new FakeZkemKeeperSdk
        {
            ConnectResult = true,
            SerialNumber = "ENRICHED-SN-1\0",
            FirmwareVersion = "6.70\0",
            SysOptions = { ["~DeviceName"] = "K40Pro\0", ["MAC"] = "00:17:61:AA:BB:CC\0" }
        };
        var enrichSdk2 = new FakeZkemKeeperSdk
        {
            ConnectResult = true,
            SerialNumber = "ENRICHED-SN-2",
            Platform = "",
            ProductCode = "MB160",
            FirmwareVersion = "6.80",
            SysOptions = { ["~MAC"] = "11:22:33:44:55:66" }
        };

        var svc = new ZKTecoDiscoveryService(_logger.Object, () => (callIndex++) switch
        {
            0 => searchSdk,
            1 => enrichSdk1,
            _ => enrichSdk2
        });

        var result = await svc.DiscoverDevicesAsync();

        result.Should().HaveCount(2);
        result[0].SerialNumber.Should().Be("ENRICHED-SN-1");
        result[0].DeviceName.Should().Be("K40Pro");
        result[0].FirmwareVersion.Should().Be("6.70");

        result[1].SerialNumber.Should().Be("ENRICHED-SN-2");
        result[1].DeviceName.Should().Be("MB160");
        result[1].MacAddress.Should().Be("11:22:33:44:55:66");
    }

    [Fact]
    public async Task DiscoverDevicesAsync_FallsBackGracefully_WhenEnrichmentConnectionFails()
    {
        var callIndex = 0;
        var searchSdk = new FakeZkemKeeperSdk
        {
            SearchDeviceResult = true,
            SearchDeviceBuffer = "IP=192.168.1.99,MAC=00:11:22:33:44:55"
        };
        var enrichSdk = new FakeZkemKeeperSdk { ConnectResult = false };

        var svc = new ZKTecoDiscoveryService(_logger.Object, () => (callIndex++) == 0 ? searchSdk : enrichSdk);

        var result = await svc.DiscoverDevicesAsync();

        result.Should().ContainSingle();
        result[0].DeviceName.Should().Be("Dispositivo ZKTeco");
        result[0].SerialNumber.Should().BeEmpty();
    }

    [Fact]
    public async Task DiscoverDevicesAsync_ReturnsEmpty_WhenSearchReturnsFalseOrThrows()
    {
        var sdk = new FakeZkemKeeperSdk { SearchDeviceResult = false };
        var svc = new ZKTecoDiscoveryService(_logger.Object, () => sdk);
        (await svc.DiscoverDevicesAsync()).Should().BeEmpty();

        var throwingSvc = new ZKTecoDiscoveryService(_logger.Object, () => throw new InvalidOperationException("no com"));
        (await throwingSvc.DiscoverDevicesAsync()).Should().BeEmpty();
    }
}
