using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class HangfireJobControlServiceTests
{
    [Fact]
    public async Task Lifecycle_WhenJobStorageNotRegistered_HandlesErrorsGracefully()
    {
        var sp = new ServiceCollection().BuildServiceProvider();
        using var sut = new HangfireJobControlService(sp, NullLogger<HangfireJobControlService>.Instance);

        await sut.StartAsync(CancellationToken.None);
        await sut.PauseBackgroundJobsAsync();
        await sut.ResumeBackgroundJobsAsync();
        await sut.StopAsync(CancellationToken.None);

        // Calling StartAsync / ResumeBackgroundJobsAsync after StopAsync (disposed) is a safe no-op
        await sut.StartAsync(CancellationToken.None);
        await sut.ResumeBackgroundJobsAsync();
    }

    [Fact]
    public async Task Lifecycle_WithMockedJobStorage_StartsPausesResumesAndStopsServer()
    {
        var connectionMock = new Mock<IStorageConnection>();
        connectionMock.Setup(c => c.GetAllEntriesFromHash(It.IsAny<string>())).Returns(new Dictionary<string, string>());
        connectionMock.Setup(c => c.GetFirstByLowestScoreFromSet(It.IsAny<string>(), It.IsAny<double>(), It.IsAny<double>())).Returns(string.Empty);
        connectionMock.Setup(c => c.AcquireDistributedLock(It.IsAny<string>(), It.IsAny<TimeSpan>())).Returns(Mock.Of<IDisposable>());

        var storageMock = new Mock<JobStorage>();
        storageMock.Setup(s => s.GetConnection()).Returns(connectionMock.Object);

        var services = new ServiceCollection();
        services.AddSingleton(storageMock.Object);
        services.AddSingleton(new BackgroundJobServerOptions
        {
            WorkerCount = 1,
            ShutdownTimeout = TimeSpan.FromSeconds(1),
            ServerCheckInterval = TimeSpan.FromMinutes(10),
            HeartbeatInterval = TimeSpan.FromMinutes(10),
            SchedulePollingInterval = TimeSpan.FromMinutes(10)
        });
        using var sp = services.BuildServiceProvider();

        using var sut = new HangfireJobControlService(sp, NullLogger<HangfireJobControlService>.Instance);

        await sut.StartAsync(CancellationToken.None);
        // Second StartAsync while already started is a no-op
        await sut.StartAsync(CancellationToken.None);

        await sut.PauseBackgroundJobsAsync();
        // Pausing again when already stopped hits the else branch
        await sut.PauseBackgroundJobsAsync();

        await sut.ResumeBackgroundJobsAsync();
        await sut.StopAsync(CancellationToken.None);
    }
}
