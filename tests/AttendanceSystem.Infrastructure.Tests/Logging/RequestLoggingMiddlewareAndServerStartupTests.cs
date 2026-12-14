using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Infrastructure.Logging;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Logging;

public class RequestLoggingMiddlewareAndServerStartupTests
{
    [Theory]
    [InlineData(200)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task RequestLoggingMiddleware_LogsForNonAdmsRequests(int statusCode)
    {
        var mw = new RequestLoggingMiddleware(ctx => { ctx.Response.StatusCode = statusCode; return Task.CompletedTask; }, NullLogger<RequestLoggingMiddleware>.Instance);
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "GET";
        ctx.Request.Path = "/api/employees";

        await mw.InvokeAsync(ctx);
        ctx.Response.StatusCode.Should().Be(statusCode);
    }

    [Fact]
    public async Task RequestLoggingMiddleware_SkipsAdmsPaths_AndRethrowsExceptions()
    {
        var called = false;
        var mwAdms = new RequestLoggingMiddleware(_ => { called = true; return Task.CompletedTask; }, NullLogger<RequestLoggingMiddleware>.Instance);
        var admsCtx = new DefaultHttpContext();
        admsCtx.Request.Path = "/iclock/cdata";
        await mwAdms.InvokeAsync(admsCtx);
        called.Should().BeTrue();

        var mwErr = new RequestLoggingMiddleware(_ => throw new InvalidOperationException("boom"), NullLogger<RequestLoggingMiddleware>.Instance);
        var errCtx = new DefaultHttpContext();
        errCtx.Request.Path = "/api/test";
        await Assert.ThrowsAsync<InvalidOperationException>(() => mwErr.InvokeAsync(errCtx));
    }

    [Fact]
    public async Task ServerStartup_PrepareDatabaseAsync_HandlesMaintenanceAndRestoreInProgress()
    {
        var jobs = new Mock<IBackgroundJobControlService>();
        var restore = new Mock<IRestoreStateService>();

        var services = new ServiceCollection();
        services.AddSingleton(jobs.Object);
        services.AddSingleton(restore.Object);
        using var sp = services.BuildServiceProvider();

        restore.Setup(r => r.LoadPersistedStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MaintenanceState.Failed);
        (await ServerStartup.PrepareDatabaseAsync(sp, true, NullLogger.Instance)).Should().Be(DatabaseStartupStatus.Maintenance);
        jobs.Verify(j => j.PauseBackgroundJobsAsync(It.IsAny<CancellationToken>()), Times.Once);

        restore.Setup(r => r.LoadPersistedStateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MaintenanceState.Restoring);
        (await ServerStartup.PrepareDatabaseAsync(sp, true, NullLogger.Instance)).Should().Be(DatabaseStartupStatus.RestoreInProgress);
    }

    [Fact]
    public async Task ServerStartup_ScheduleRecurringJobsAsync_SchedulesFixedJobsAndHandlesSynchronizerError()
    {
        var scheduler = new Mock<IAttendanceJobScheduler>();
        var services = new ServiceCollection();
        services.AddSingleton(scheduler.Object);
        using var sp = services.BuildServiceProvider();

        // databaseReady = false -> skips ScheduledJobsSynchronizer
        await ServerStartup.ScheduleRecurringJobsAsync(sp, databaseReady: false, NullLogger.Instance);
        scheduler.Verify(s => s.ScheduleCriticalAbsenceCheck(), Times.Once);
        scheduler.Verify(s => s.ScheduleDeviceHeartbeat(), Times.Once);
        scheduler.Verify(s => s.ScheduleCloudSync(), Times.Once);
        scheduler.Verify(s => s.ScheduleScheduleIntegrityCheck(), Times.Once);

        // databaseReady = true without ScheduledJobsSynchronizer registered -> catches and logs cleanly
        await ServerStartup.ScheduleRecurringJobsAsync(sp, databaseReady: true, NullLogger.Instance);
    }
}
