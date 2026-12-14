using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Queries;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class DeviceQueriesTests
{
    private sealed class InMemoryDbContextFactory : IDbContextFactory<AttendanceDbContext>
    {
        private readonly DbContextOptions<AttendanceDbContext> _options;
        public InMemoryDbContextFactory(string dbName)
        {
            _options = new DbContextOptionsBuilder<AttendanceDbContext>()
                .UseInMemoryDatabase(dbName)
                .Options;
        }
        public AttendanceDbContext CreateDbContext() => new(_options, new Mock<IPublisher>().Object);
    }

    [Fact]
    public async Task GetAllDevicesAsync_AndGetDeviceByIdAsync_ResolveStatusForAdmsAndSdkDevices()
    {
        var factory = new InMemoryDbContextFactory($"DeviceQueries_{Guid.NewGuid()}");
        var admsOnline = Device.Create("DEV-ADMS-ON", "Reloj Online", "10.0.0.1", 4370, DeviceBrand.ZKTeco, "Entrada", downloadMethod: DeviceDownloadMethod.Adms, serialNumber: "SN-ON");
        var admsOffline = Device.Create("DEV-ADMS-OFF", "Reloj Offline", "10.0.0.2", 4370, DeviceBrand.ZKTeco, "Salida", downloadMethod: DeviceDownloadMethod.Adms, serialNumber: "SN-OFF");
        var admsError = Device.Create("DEV-ADMS-ERR", "Reloj Error", "10.0.0.3", 4370, DeviceBrand.ZKTeco, "Bodega", downloadMethod: DeviceDownloadMethod.Adms, serialNumber: "SN-ERR");
        admsError.RecordFailedDownload("boom");
        var sdkDevice = Device.Create("DEV-SDK", "Reloj SDK", "10.0.0.4", 4370, DeviceBrand.ZKTeco, "Oficina", downloadMethod: DeviceDownloadMethod.Sdk);
        sdkDevice.RecordSuccessfulDownload(1);

        await using (var ctx = factory.CreateDbContext())
        {
            ctx.Devices.AddRange(admsOnline, admsOffline, admsError, sdkDevice);
            await ctx.SaveChangesAsync();
        }

        var heartbeat = new Mock<IDeviceHeartbeatTracker>();
        heartbeat.Setup(h => h.IsDeviceOnline("SN-ON", "DEV-ADMS-ON")).Returns(true);
        heartbeat.Setup(h => h.GetLastActivity("SN-ON", "DEV-ADMS-ON")).Returns(DateTime.UtcNow);
        heartbeat.Setup(h => h.IsDeviceOnline("SN-OFF", "DEV-ADMS-OFF")).Returns(false);
        heartbeat.Setup(h => h.IsDeviceOnline("SN-ERR", "DEV-ADMS-ERR")).Returns(false);

        var sut = new DeviceQueries(factory, heartbeat.Object);

        var all = (await sut.GetAllDevicesAsync()).ToList();
        all.Should().HaveCount(4);
        all.Single(d => d.DeviceId == "DEV-ADMS-ON").Status.Should().Be(DeviceStatus.Online.Name);
        all.Single(d => d.DeviceId == "DEV-ADMS-OFF").Status.Should().Be(DeviceStatus.Offline.Name);
        all.Single(d => d.DeviceId == "DEV-ADMS-ERR").Status.Should().Be(DeviceStatus.Error.Name);
        all.Single(d => d.DeviceId == "DEV-SDK").Status.Should().Be(DeviceStatus.Online.Name);

        (await sut.GetDeviceByIdAsync("")).Should().BeNull();
        (await sut.GetDeviceByIdAsync("DOES-NOT-EXIST")).Should().BeNull();

        var single = await sut.GetDeviceByIdAsync("DEV-ADMS-ON");
        single.Should().NotBeNull();
        single!.Status.Should().Be(DeviceStatus.Online.Name);
    }
}
