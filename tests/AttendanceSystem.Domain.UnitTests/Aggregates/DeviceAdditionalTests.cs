using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class DeviceAdditionalTests
{
    [Fact]
    public void UpdateConfiguration_StatusTransitions_AndHardwareInfo_ShouldWork()
    {
        var device = Device.Create("DEV-1", "Reloj 1", "192.168.1.10", 4370, DeviceBrand.ZKTeco, "Entrada");
        device.SetDeviceType("Biometric");
        device.SetTimeZone("America/Mexico_City");
        device.DeviceType.Should().Be("Biometric");

        // Activate when already active throws
        ((Action)(() => device.Activate())).Should().Throw<DomainException>();

        // UpdateConfiguration validations
        ((Action)(() => device.UpdateConfiguration("", "192.168.1.10", 4370, DeviceBrand.ZKTeco, "Loc", false, DeviceDownloadMethod.Sdk)))
            .Should().Throw<DomainException>();
        ((Action)(() => device.UpdateConfiguration("R1", "", 4370, DeviceBrand.ZKTeco, "Loc", false, DeviceDownloadMethod.Sdk)))
            .Should().Throw<DomainException>();
        ((Action)(() => device.UpdateConfiguration("R1", "invalid-ip", 4370, DeviceBrand.ZKTeco, "Loc", false, DeviceDownloadMethod.Sdk)))
            .Should().Throw<DomainException>();

        device.UpdateConfiguration("Reloj 1B", "192.168.1.20", 4370, DeviceBrand.ZKTeco, "Lobby", true,
            DeviceDownloadMethod.Adms, serialNumber: "SN-999", timeZoneId: "America/Monterrey");
        device.TimeZoneId.Should().Be("America/Monterrey");
        device.HardwareInfo.SerialNumber.Should().Be("SN-999");

        var hw = new DeviceHardwareInfo("SN-1000", "Ver 6.60", "ZLM60", 1000, 500, 200, 50000, 100, 50, 1000, 100000, "2.4.1", "6.3.1", "AA:BB:CC:DD:EE:FF");
        device.UpdateDeviceInfo(hw);
        device.HardwareInfo.Should().Be(hw);

        var dlTime = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        device.UpdateLastDownloadAt(dlTime);
        device.LastDownloadAt.Should().Be(dlTime);
        device.ResetLastDownloadAt();
        device.LastDownloadAt.Should().BeNull();

        device.MarkAsOnline();
        device.Status.Should().Be(DeviceStatus.Online);
        device.MarkAsOffline();
        device.Status.Should().Be(DeviceStatus.Offline);
    }

    [Fact]
    public void DeviceStatus_FromValue_ShouldReturnAllValidAndThrowOnInvalid()
    {
        DeviceStatus.FromValue(1).Should().Be(DeviceStatus.Online);
        DeviceStatus.FromValue(2).Should().Be(DeviceStatus.Offline);
        DeviceStatus.FromValue(3).Should().Be(DeviceStatus.Disconnected);
        DeviceStatus.FromValue(4).Should().Be(DeviceStatus.Error);

        ((Action)(() => DeviceStatus.FromValue(99))).Should().Throw<DomainException>();
    }
}
