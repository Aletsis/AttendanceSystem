using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Features.Attendance.Commands.RecordAttendance;
using AttendanceSystem.Application.Features.Attendance.EventHandlers;
using AttendanceSystem.Application.Features.CloudSync.Commands.SyncCloudLogs;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Events;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.CloudSync;

public class CloudSyncConsolidationAndErrorTests
{
    [Fact]
    public async Task AttendanceRecordedEventHandler_TwoSingleCommitsSameScopeSameDay_BothRequestConsolidation()
    {
        var consolidationRepo = new Mock<IAttendanceConsolidationRepository>();
        var wakeup = new Mock<IConsolidationWakeup>();
        var tracker = new ConsolidationRequestTracker();
        var handler = new AttendanceRecordedEventHandler(
            consolidationRepo.Object,
            wakeup.Object,
            NullLogger<AttendanceRecordedEventHandler>.Instance,
            tracker);

        var empId = EmployeeId.From("100");
        var workDate = new DateOnly(2026, 12, 17);
        var punch1 = new AttendanceRecordedEvent(AttendanceRecordId.CreateNew(), empId, new DateTime(2026, 12, 17, 14, 0, 0, DateTimeKind.Utc), CheckType.CheckIn, workDate);
        var punch2 = new AttendanceRecordedEvent(AttendanceRecordId.CreateNew(), empId, new DateTime(2026, 12, 17, 23, 0, 0, DateTimeKind.Utc), CheckType.CheckOut, workDate);

        await handler.Handle(punch1, CancellationToken.None);
        await handler.Handle(punch2, CancellationToken.None);

        consolidationRepo.Verify(
            r => r.RequestAsync(empId, new DateTime(2026, 12, 17), new DateTime(2026, 12, 17), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        wakeup.Verify(w => w.Signal(), Times.Exactly(2));
    }

    [Fact]
    public async Task AttendanceRecordedBatchHandler_ClearsTrackerOnBatchCompleted_SoNextCommitRequestsAgain()
    {
        var consolidationRepo = new Mock<IAttendanceConsolidationRepository>();
        var wakeup = new Mock<IConsolidationWakeup>();
        var tracker = new ConsolidationRequestTracker();
        var batchHandler = new AttendanceRecordedBatchHandler(consolidationRepo.Object, tracker);
        var singleHandler = new AttendanceRecordedEventHandler(
            consolidationRepo.Object,
            wakeup.Object,
            NullLogger<AttendanceRecordedEventHandler>.Instance,
            tracker);

        var empId = EmployeeId.From("100");
        var workDate = new DateOnly(2026, 12, 17);
        var e1 = new AttendanceRecordedEvent(AttendanceRecordId.CreateNew(), empId, new DateTime(2026, 12, 17, 14, 0, 0, DateTimeKind.Utc), CheckType.CheckIn, workDate);
        var e2 = new AttendanceRecordedEvent(AttendanceRecordId.CreateNew(), empId, new DateTime(2026, 12, 17, 23, 0, 0, DateTimeKind.Utc), CheckType.CheckOut, workDate);

        // 1er commit (lote): batch registra en bloque; eventos individuales del mismo commit se omiten
        await batchHandler.Handle(new AttendanceRecordedBatch(new[] { e1, e2 }), CancellationToken.None);
        await singleHandler.Handle(e1, CancellationToken.None);
        await singleHandler.Handle(e2, CancellationToken.None);
        await batchHandler.Handle(new AttendanceRecordedBatchCompleted(), CancellationToken.None);

        consolidationRepo.Verify(r => r.RequestAsync(It.IsAny<EmployeeId>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);

        // 2do commit en el mismo scope: el tracker fue limpiado y debe volver a solicitar consolidación
        var e3 = new AttendanceRecordedEvent(AttendanceRecordId.CreateNew(), empId, new DateTime(2026, 12, 17, 23, 30, 0, DateTimeKind.Utc), CheckType.CheckOut, workDate);
        await singleHandler.Handle(e3, CancellationToken.None);

        consolidationRepo.Verify(
            r => r.RequestAsync(empId, new DateTime(2026, 12, 17), new DateTime(2026, 12, 17), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RecordAttendanceCommand_CloudSync_UsesEmployeeTimeZoneAndTrimsEmployeeId()
    {
        var attendanceRepo = new Mock<IAttendanceRepository>();
        attendanceRepo
            .Setup(r => r.GetByIdentitiesAsync(It.IsAny<IReadOnlyCollection<(EmployeeId, DateTime)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceRecord>());

        var unitOfWork = new Mock<IUnitOfWork>();
        var timeNormalizer = new Mock<ITimeNormalizer>();
        var utcTime = new DateTime(2026, 12, 18, 1, 30, 0, DateTimeKind.Utc);
        timeNormalizer.Setup(t => t.ToUtc(utcTime, "America/Tijuana")).Returns(utcTime);
        timeNormalizer.Setup(t => t.ToWorkDate(utcTime, "America/Tijuana")).Returns(new DateOnly(2026, 12, 17));
        timeNormalizer.Setup(t => t.ToCivilTime(utcTime, "America/Tijuana")).Returns(new DateTime(2026, 12, 17, 17, 30, 0));

        var tzResolver = new Mock<IAuthoritativeTimeZoneResolver>();
        tzResolver.Setup(r => r.ResolveForEmployeeAsync(EmployeeId.From("100"), It.IsAny<CancellationToken>()))
            .ReturnsAsync("America/Tijuana");

        var handler = new RecordAttendanceCommandHandler(
            attendanceRepo.Object,
            unitOfWork.Object,
            timeNormalizer.Object,
            tzResolver.Object,
            NullLogger<RecordAttendanceCommandHandler>.Instance);

        var result = await handler.Handle(
            new RecordAttendanceCommand(" 100 ", "CLOUD_RELOJ_EXT", utcTime, VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id, TimeZoneId: null, Source: "CLOUD_SYNC"),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        tzResolver.Verify(r => r.ResolveForEmployeeAsync(EmployeeId.From("100"), It.IsAny<CancellationToken>()), Times.Once);
        tzResolver.Verify(r => r.ResolveForDeviceAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SyncCloudLogsCommand_UploadFailure_StillAttemptsDownloadAndReportsError()
    {
        var transferService = new Mock<ILogTransferService>();
        transferService.Setup(t => t.RetryPendingTransfersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Failure("Timeout subiendo"));

        var cloudSyncService = new Mock<ICloudLogSyncService>();
        cloudSyncService.Setup(c => c.SyncPendingLogsForBranchesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(5));

        var branchRepo = new Mock<IBranchRepository>();
        branchRepo.Setup(b => b.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Branch.Create("A01", "Matriz", "Dir", isExternal: false) });

        var handler = new SyncCloudLogsCommandHandler(
            cloudSyncService.Object,
            transferService.Object,
            branchRepo.Object,
            NullLogger<SyncCloudLogsCommandHandler>.Instance);

        var result = await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Contain("Timeout subiendo");
        cloudSyncService.Verify(
            c => c.SyncPendingLogsForBranchesAsync(It.Is<IEnumerable<string>>(codes => codes.Contains("A01")), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
