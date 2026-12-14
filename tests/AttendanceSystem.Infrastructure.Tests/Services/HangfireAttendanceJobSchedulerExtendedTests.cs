using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.CheckCriticalAbsences;
using AttendanceSystem.Application.Features.Attendance.Commands.DownloadFromAllDevices;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Automation.Commands.SendDailyReport;
using AttendanceSystem.Application.Features.Backup.Commands;
using AttendanceSystem.Application.Features.CloudSync.Commands.SyncCloudLogs;
using AttendanceSystem.Application.Features.Devices.Commands.MonitorDeviceHealth;
using AttendanceSystem.Application.Features.Employees.Commands.SyncEmployeeBiometrics;
using AttendanceSystem.Application.Features.ExternalEmployees.Commands.SyncExternalEmployeeBiometrics;
using AttendanceSystem.Application.Features.Roster.Commands.ExtendRotationPatterns;
using AttendanceSystem.Application.Features.Shifts.Commands.CheckScheduleIntegrity;
using AttendanceSystem.Infrastructure.Exceptions;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using MediatR;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class HangfireAttendanceJobSchedulerExtendedTests
{
    [Fact]
    public void Scheduler_SchedulesDisablesAndEnqueuesAllJobs()
    {
        var recurring = new Mock<IRecurringJobManager>();
        var bg = new Mock<IBackgroundJobClient>();
        var sut = new HangfireAttendanceJobScheduler(recurring.Object, bg.Object);

        HangfireAttendanceJobScheduler.ResolveTimeZone("America/Mexico_City").Should().NotBeNull();
        HangfireAttendanceJobScheduler.ResolveTimeZone("Invalid/Zone_XYZ").Should().Be(TimeZoneInfo.Local);
        HangfireAttendanceJobScheduler.ResolveTimeZone(null).Should().Be(TimeZoneInfo.Local);

        sut.ScheduleAutoDownload(new TimeSpan(22, 30, 0), "America/Mexico_City");
        sut.DisableAutoDownload();
        sut.ScheduleCriticalAbsenceCheck();
        sut.ScheduleAutoBackup(new TimeSpan(2, 15, 0), "America/Mexico_City");
        sut.DisableAutoBackup();
        sut.ScheduleAutoReport(new TimeSpan(7, 0, 0), "America/Mexico_City");
        sut.DisableAutoReport();
        sut.ScheduleDeviceHeartbeat();
        sut.ScheduleCloudSync();
        sut.ScheduleScheduleIntegrityCheck();
        sut.ScheduleDailyCalculation("America/Mexico_City");
        sut.EnqueueBiometricSync("D1", new[] { "100", "101" });
        sut.EnqueueExternalBiometricSync("D1", new[] { "EXT1" });
        sut.EnqueueDeviceCatchUp("D1");

        recurring.Verify(r => r.AddOrUpdate(It.IsAny<string>(), It.IsAny<Job>(), It.IsAny<string>(), It.IsAny<RecurringJobOptions>()), Times.Exactly(9));
        recurring.Verify(r => r.RemoveIfExists(It.IsAny<string>()), Times.Exactly(3));
        bg.Verify(b => b.Create(It.IsAny<Job>(), It.IsAny<IState>()), Times.Exactly(4));
    }

    [Fact]
    public async Task AttendanceJobs_ExecutesAllJobMethods_SuccessAndFailurePaths()
    {
        var mediator = new Mock<IMediator>();
        var sut = new AttendanceJobs(mediator.Object);

        // CalculatePreviousDay & AutoClosePeriods
        mediator.Setup(m => m.Send(It.IsAny<CalculatePreviousDayCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        await sut.CalculatePreviousDay(null, CancellationToken.None);

        mediator.Setup(m => m.Send(It.IsAny<AutoClosePeriodsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        await sut.AutoClosePeriods(null, CancellationToken.None);

        // CheckCriticalAbsences success & failure
        mediator.Setup(m => m.Send(It.IsAny<CheckCriticalAbsencesCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(0));
        await sut.CheckCriticalAbsences(CancellationToken.None);
        mediator.Setup(m => m.Send(It.IsAny<CheckCriticalAbsencesCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.CheckCriticalAbsences(CancellationToken.None));

        // CheckScheduleIntegrity success & failure
        mediator.Setup(m => m.Send(It.IsAny<ExtendRotationPatternsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
        mediator.Setup(m => m.Send(It.IsAny<CheckScheduleIntegrityCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(0));
        await sut.CheckScheduleIntegrity(CancellationToken.None);
        mediator.Setup(m => m.Send(It.IsAny<CheckScheduleIntegrityCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.CheckScheduleIntegrity(CancellationToken.None));

        // PerformAutoBackup (including legacy parameterless overload)
        mediator.Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new BackupResultDto { Success = true });
        await sut.PerformAutoBackup();
        mediator.Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new BackupResultDto { Success = false, Message = "disk full" });
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.PerformAutoBackup());

        // SendAutoReport (including legacy parameterless overload)
        mediator.Setup(m => m.Send(It.IsAny<SendDailyReportCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<bool>.Success(true));
        await sut.SendAutoReport();
        mediator.Setup(m => m.Send(It.IsAny<SendDailyReportCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<bool>.Failure("smtp err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.SendAutoReport());

        // MonitorDeviceHealth
        mediator.Setup(m => m.Send(It.IsAny<MonitorDeviceHealthCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(0));
        await sut.MonitorDeviceHealth(CancellationToken.None);
        mediator.Setup(m => m.Send(It.IsAny<MonitorDeviceHealthCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.MonitorDeviceHealth(CancellationToken.None));

        // SyncDeviceBiometrics & SyncEmployeeBiometrics
        mediator.Setup(m => m.Send(It.IsAny<SyncEmployeeBiometricsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(1));
        await sut.SyncEmployeeBiometrics("D1", "100");
        mediator.Setup(m => m.Send(It.IsAny<SyncEmployeeBiometricsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.SyncDeviceBiometrics("D1", new[] { "100" }, CancellationToken.None));

        // SyncExternalDeviceBiometrics
        mediator.Setup(m => m.Send(It.IsAny<SyncExternalEmployeeBiometricsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(1));
        await sut.SyncExternalDeviceBiometrics("D1", new[] { "E1" }, CancellationToken.None);
        mediator.Setup(m => m.Send(It.IsAny<SyncExternalEmployeeBiometricsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.SyncExternalDeviceBiometrics("D1", new[] { "E1" }, CancellationToken.None));

        // SyncCloudLogs
        mediator.Setup(m => m.Send(It.IsAny<SyncCloudLogsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<SyncCloudLogsResultDto>.Success(new SyncCloudLogsResultDto(0, 0)));
        await sut.SyncCloudLogs(CancellationToken.None);
        mediator.Setup(m => m.Send(It.IsAny<SyncCloudLogsCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result<SyncCloudLogsResultDto>.Failure("err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.SyncCloudLogs(CancellationToken.None));

        // DownloadFromAllDevices (legacy overload) & CatchUpDeviceDownload
        mediator.Setup(m => m.Send(It.IsAny<DownloadFromAllDevicesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadResultDto>>.Success(new[] { new DownloadResultDto("D1", 0, DateTime.UtcNow, Success: false, ErrorMessage: "timeout") }));
        await sut.DownloadFromAllDevices();
        await sut.CatchUpDeviceDownload("D1", CancellationToken.None);

        // ProcessAttendance success & failure
        mediator.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
        await sut.ProcessAttendance(DateTime.Today.AddDays(-1), DateTime.Today, "100");
        await sut.ProcessAttendance(DateTime.Today.AddDays(-1), DateTime.Today, null);

        mediator.Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("calc err"));
        await Assert.ThrowsAsync<JobExecutionFailedException>(() => sut.ProcessAttendance(DateTime.Today, DateTime.Today, "100"));
    }
}
