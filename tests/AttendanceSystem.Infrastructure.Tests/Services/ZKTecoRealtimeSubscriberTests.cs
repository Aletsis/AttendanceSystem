using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Infrastructure.Services.ZKTecoRealtime;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class ZKTecoRealtimeSubscriberTests
{
    private static ZKTecoRealtimeDispatcher CreateDispatcher(IServiceScopeFactory scopeFactory) => new(
        scopeFactory,
        new Mock<IDeviceHeartbeatTracker>().Object,
        NullLogger<ZKTecoRealtimeDispatcher>.Instance);

    [Fact]
    public async Task ExecuteAsync_WhenDisabled_ExitsImmediately()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ZKTecoRealtimeSubscriber.EnabledKey] = "false" })
            .Build();

        using var sp = new ServiceCollection().BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
        var subscriber = new ZKTecoRealtimeSubscriber(
            config,
            scopeFactory,
            CreateDispatcher(scopeFactory),
            NullLogger<ZKTecoRealtimeSubscriber>.Instance);

        await subscriber.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await subscriber.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ExecuteAsync_WhenEnabledAndServiceUnreachable_RetriesAndFlushesOnStop()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ZKTecoRealtimeSubscriber.EnabledKey] = "true",
                ["ZKTecoService:Url"] = "http://127.0.0.1:1",
                ["ZKTecoService:ApiKey"] = "test-key"
            })
            .Build();

        var devRepo = new Mock<IDeviceRepository>();
        var d1 = Device.Create("D1", "Reloj 1", "10.0.0.5", 4370, DeviceBrand.ZKTeco, "Entrada", downloadMethod: DeviceDownloadMethod.Sdk);
        d1.SetRealtimeEnabled(true);
        devRepo.Setup(r => r.GetActiveDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { d1 });

        var services = new ServiceCollection();
        services.AddSingleton(devRepo.Object);
        using var sp = services.BuildServiceProvider();
        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

        var subscriber = new ZKTecoRealtimeSubscriber(
            config,
            scopeFactory,
            CreateDispatcher(scopeFactory),
            NullLogger<ZKTecoRealtimeSubscriber>.Instance);

        await subscriber.StartAsync(CancellationToken.None);
        await Task.Delay(650); // Allows SyncDevicesAsync attempt + at least 1 FlushLoopAsync tick (500ms)
        await subscriber.StopAsync(CancellationToken.None);

        devRepo.Verify(r => r.GetActiveDevicesAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }
}
