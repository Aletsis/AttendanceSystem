using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class AttendanceConsolidationWorkerTests
{
    private static ConsolidationOptions FastOptions() => new()
    {
        PollInterval = TimeSpan.FromMilliseconds(20),
        HealthCheckInterval = TimeSpan.Zero,
        PurgeInterval = TimeSpan.Zero,
        AlertPendingAge = TimeSpan.FromSeconds(30)
    };

    [Fact]
    public async Task DrainOnceAsync_WhenRestoreStateBlocksWrites_ReturnsZeroWithoutClaiming()
    {
        var restoreState = new Mock<IRestoreStateService>();
        restoreState.SetupGet(r => r.CanWrite).Returns(false);
        var repo = new Mock<IAttendanceConsolidationRepository>();

        var services = new ServiceCollection();
        services.AddSingleton(restoreState.Object);
        services.AddSingleton(repo.Object);
        using var sp = services.BuildServiceProvider();

        var worker = new AttendanceConsolidationWorker(
            sp.GetRequiredService<IServiceScopeFactory>(),
            new ConsolidationWakeupSignal(),
            FastOptions(),
            NullLogger<AttendanceConsolidationWorker>.Instance);

        worker.ConsumerId.Should().StartWith("consolidation:");
        var handled = await worker.DrainOnceAsync(CancellationToken.None);

        handled.Should().Be(0);
        repo.Verify(r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MonitorHealthAsync_RaisesAndResolvesAlerts_AndHandlesErrors()
    {
        var repo = new Mock<IAttendanceConsolidationRepository>();
        var outbox = new Mock<IOutboxMonitor>();

        var services = new ServiceCollection();
        services.AddSingleton(repo.Object);
        services.AddSingleton(outbox.Object);
        using var sp = services.BuildServiceProvider();

        var worker = new AttendanceConsolidationWorker(
            sp.GetRequiredService<IServiceScopeFactory>(),
            new ConsolidationWakeupSignal(),
            FastOptions(),
            NullLogger<AttendanceConsolidationWorker>.Instance);

        // First call: all alerts active
        repo.Setup(r => r.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsolidationHealth(5, 1, 2, DateTime.UtcNow.AddMinutes(-5), 3, Array.Empty<AttendanceConsolidationRequest>()));
        outbox.Setup(o => o.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OutboxHealth(3, 0, 1, null, Array.Empty<OutboxFailure>()));

        await worker.MonitorHealthAsync(CancellationToken.None);

        AttendanceTelemetry.LastHealth.Should().NotBeNull();
        AttendanceTelemetry.LastHealth!.PendingRequests.Should().Be(5);
        AttendanceTelemetry.LastHealth.FailedRequests.Should().Be(2);
        AttendanceTelemetry.LastHealth.DeadLetters.Should().Be(1);

        // Second call: all alerts resolved
        repo.Setup(r => r.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsolidationHealth(0, 0, 0, null, 0, Array.Empty<AttendanceConsolidationRequest>()));
        outbox.Setup(o => o.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OutboxHealth(0, 0, 0, null, Array.Empty<OutboxFailure>()));

        await worker.MonitorHealthAsync(CancellationToken.None);

        AttendanceTelemetry.LastHealth.FailedRequests.Should().Be(0);

        // Third call: repo throws -> swallowed gracefully
        repo.Setup(r => r.GetHealthAsync(5, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db err"));
        await worker.MonitorHealthAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ExecuteAsync_RunsDrainPurgeMonitorAndStopsCleanly()
    {
        var repo = new Mock<IAttendanceConsolidationRepository>();
        repo.Setup(r => r.ClaimAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ConsolidationClaim>());
        repo.Setup(r => r.PurgeFinishedAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(2);
        repo.Setup(r => r.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsolidationHealth(0, 0, 0, null, 0, Array.Empty<AttendanceConsolidationRequest>()));

        var outbox = new Mock<IOutboxMonitor>();
        outbox.Setup(o => o.PurgeProcessedAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(3);
        outbox.Setup(o => o.GetHealthAsync(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OutboxHealth(0, 0, 0, null, Array.Empty<OutboxFailure>()));

        var services = new ServiceCollection();
        services.AddSingleton(repo.Object);
        services.AddSingleton(outbox.Object);
        using var sp = services.BuildServiceProvider();

        var worker = new AttendanceConsolidationWorker(
            sp.GetRequiredService<IServiceScopeFactory>(),
            new ConsolidationWakeupSignal(),
            FastOptions(),
            NullLogger<AttendanceConsolidationWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(80);
        await worker.StopAsync(CancellationToken.None);

        repo.Verify(r => r.PurgeFinishedAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        outbox.Verify(o => o.PurgeProcessedAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }
}
