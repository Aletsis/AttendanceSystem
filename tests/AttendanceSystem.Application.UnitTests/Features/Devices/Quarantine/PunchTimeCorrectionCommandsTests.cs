using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Devices.Quarantine;
using AttendanceSystem.Application.UnitTests.Features.Attendance.Phase02;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.PeriodClosureAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Devices.Quarantine;

public class PunchTimeCorrectionCommandsTests
{
    private const string UtcZone = "UTC";
    private const string MexicoZone = "America/Mexico_City";

    private static readonly DateTime NowUtc = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.UtcNow.Day, 14, 0, 0, DateTimeKind.Utc);

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(NowUtc);
    }

    private sealed class FakeLockService : IAttendanceCalculationLockService
    {
        public Task AcquireAsync(IEnumerable<EmployeeId> employeeIds, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static (
        CorrectDevicePunchTimesCommandHandler Handler,
        Mock<IDeviceRepository> Devices,
        Mock<IPunchTimeCorrectionRepository> Corrections,
        Mock<IAttendanceRepository> Attendance,
        Mock<IPunchAssignmentRepository> Assignments,
        Mock<IAttendanceConsolidationRepository> Consolidations,
        Mock<IConsolidationWakeup> Wakeup,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<IAttendanceAdjustmentRepository> Adjustments,
        InMemoryPeriodClosureRepository Closures)
        CreateCorrectionHandler(string deviceZone = UtcZone, bool authenticated = true)
    {
        var devices = new Mock<IDeviceRepository>();
        var device = Device.Create("DEV-1", "Reloj Principal", "10.0.0.1", 4370, timeZoneId: deviceZone);
        devices.Setup(r => r.GetByIdAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>())).ReturnsAsync(device);

        var corrections = new Mock<IPunchTimeCorrectionRepository>();
        var attendance = new Mock<IAttendanceRepository>();
        attendance.Setup(r => r.GetByIdentitiesAsync(It.IsAny<IReadOnlyCollection<(EmployeeId, DateTime)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceRecord>());

        var assignments = new Mock<IPunchAssignmentRepository>();
        assignments.Setup(r => r.GetByRecordIdsAsync(It.IsAny<IReadOnlyCollection<AttendanceRecordId>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<PunchAssignment>());

        var consolidations = new Mock<IAttendanceConsolidationRepository>();
        var wakeup = new Mock<IConsolidationWakeup>();
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        var tzResolver = new Mock<IAuthoritativeTimeZoneResolver>();
        tzResolver.Setup(r => r.ResolveForDeviceAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>())).ReturnsAsync(deviceZone);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(authenticated);
        currentUser.SetupGet(u => u.UserName).Returns(authenticated ? "admin.user" : null);

        var adjustments = new Mock<IAttendanceAdjustmentRepository>();
        adjustments.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<BranchId?>(), It.IsAny<EmployeeId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceAdjustment>());

        var closuresRepo = new InMemoryPeriodClosureRepository();
        var closureService = new PeriodClosureService(closuresRepo);

        var handler = new CorrectDevicePunchTimesCommandHandler(
            devices.Object, corrections.Object, attendance.Object, assignments.Object,
            consolidations.Object, wakeup.Object, uow.Object, new FakeLockService(),
            DefaultTimeNormalizer.Instance, tzResolver.Object,
            currentUser: currentUser.Object, adjustments: adjustments.Object, closures: closureService);

        return (handler, devices, corrections, attendance, assignments, consolidations, wakeup, uow, adjustments, closuresRepo);
    }

    [Fact]
    public async Task CorrectDevicePunchTimes_ValidationFailures_ReturnExpectedErrors()
    {
        var (handler, devices, _, _, _, _, _, _, _, _) = CreateCorrectionHandler();
        var from = new DateOnly(2026, 6, 1);
        var to = new DateOnly(2026, 6, 5);

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", to, from, null, 60, "razon", false), CancellationToken.None))
            .Error.Should().Contain("inválido");

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", from, from.AddDays(100), null, 60, "razon", false), CancellationToken.None))
            .Error.Should().Contain("93");

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", from, to, null, 8 * 24 * 60, "razon", false), CancellationToken.None))
            .Error.Should().Contain("7 días");

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", from, to, "Invalid/Zone_XYZ", 0, "razon", false), CancellationToken.None))
            .Error.Should().Contain("Zona horaria desconocida");

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", from, to, "  ", 0, "razon", false), CancellationToken.None))
            .Error.Should().Contain("zona correcta o un desfase");

        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", from, to, null, 60, "   ", true), CancellationToken.None))
            .Error.Should().Contain("motivo");

        devices.Setup(r => r.GetByIdAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Device?)null);
        (await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-MISSING", from, to, null, 60, "razon", false), CancellationToken.None))
            .Error.Should().Contain("Dispositivo no encontrado");
    }

    [Fact]
    public async Task CorrectDevicePunchTimes_Preview_PlansCorrectedAndSkippedRows()
    {
        var (handler, _, corrections, attendance, _, _, _, _, _, closures) = CreateCorrectionHandler(UtcZone);
        var deviceId = DeviceId.From("DEV-1");
        var emp = EmployeeId.From("EMP-1");

        // Close June 10 so punches on that day are skipped as closed period
        await closures.AddAsync(AttendancePeriodClosure.Close(new DateTime(2026, 6, 8), new DateTime(2026, 6, 14), "RH", false));

        var rNormal = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 6, 2),
            originalCheckTime: new DateTime(2026, 6, 2, 8, 0, 0), timeZoneId: UtcZone);
        var rClosed = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 6, 10),
            originalCheckTime: new DateTime(2026, 6, 10, 8, 0, 0), timeZoneId: UtcZone);
        var rCollide = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 3, 8, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 6, 3),
            originalCheckTime: new DateTime(2026, 6, 3, 8, 0, 0), timeZoneId: UtcZone);
        var existingBlocker = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 3, 9, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckOut, workDate: new DateOnly(2026, 6, 3),
            originalCheckTime: new DateTime(2026, 6, 3, 9, 0, 0), timeZoneId: UtcZone);

        corrections.Setup(r => r.GetDeviceRecordsAsync(deviceId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rNormal, rClosed, rCollide });
        attendance.Setup(r => r.GetByIdentitiesAsync(It.IsAny<IReadOnlyCollection<(EmployeeId, DateTime)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { existingBlocker });

        var res = await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 12), null, 60, "", false), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Applied.Should().BeFalse();
        res.Value.CorrectionId.Should().BeNull();
        res.Value.Corrected.Should().Be(1);
        res.Value.Skipped.Should().Be(2);
        res.Value.Rows.Should().Contain(r => r.RecordId == rClosed.Id.Value && r.SkipReason == "Periodo cerrado");
        res.Value.Rows.Should().Contain(r => r.RecordId == rCollide.Id.Value && r.SkipReason!.Contains("Ya existe un marcaje"));
    }

    [Fact]
    public async Task CorrectDevicePunchTimes_Apply_EmptyOrAllUnchanged_HandledProperly()
    {
        var (handler, _, corrections, _, _, _, _, _, _, _) = CreateCorrectionHandler(UtcZone);
        var deviceId = DeviceId.From("DEV-1");

        // No records at all
        corrections.Setup(r => r.GetDeviceRecordsAsync(deviceId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceRecord>());

        var emptyRes = await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), UtcZone, 0, "ajuste", true), CancellationToken.None);
        emptyRes.IsSuccess.Should().BeTrue();
        emptyRes.Value.Applied.Should().BeFalse();
        emptyRes.Value.Rows.Should().BeEmpty();

        // All records unchanged (same zone, 0 offset)
        var rec = AttendanceRecord.Create(EmployeeId.From("E1"), deviceId, new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 6, 2),
            originalCheckTime: new DateTime(2026, 6, 2, 8, 0, 0), timeZoneId: UtcZone);
        corrections.Setup(r => r.GetDeviceRecordsAsync(deviceId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rec });

        var unchangedRes = await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), UtcZone, 0, "ajuste", true), CancellationToken.None);
        unchangedRes.IsFailure.Should().BeTrue();
        unchangedRes.Error.Should().Contain("Ningún marcaje cambia");
    }

    [Fact]
    public async Task CorrectDevicePunchTimes_Apply_VoidsOriginalsRemovesAssignmentsRepointsAdjustmentsAndRequestsConsolidation()
    {
        var (handler, _, corrections, attendance, assignments, consolidations, wakeup, uow, adjustments, _) = CreateCorrectionHandler(UtcZone, authenticated: false);
        var deviceId = DeviceId.From("DEV-1");
        var emp = EmployeeId.From("E1");

        var rec1 = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 6, 2),
            originalCheckTime: new DateTime(2026, 6, 2, 8, 0, 0), timeZoneId: UtcZone);
        var rec2 = AttendanceRecord.Create(emp, deviceId, new DateTime(2026, 6, 2, 17, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckOut, workDate: new DateOnly(2026, 6, 2),
            originalCheckTime: new DateTime(2026, 6, 2, 17, 0, 0), timeZoneId: UtcZone);

        corrections.Setup(r => r.GetDeviceRecordsAsync(deviceId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rec1, rec2 });

        var existingAssignment = PunchAssignment.Create(rec1.Id, emp, new DateOnly(2026, 6, 2), PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic);
        assignments.Setup(r => r.GetByRecordIdsAsync(It.IsAny<IReadOnlyCollection<AttendanceRecordId>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { existingAssignment });

        var adj = AttendanceAdjustment.Create(emp, new DateTime(2026, 6, 2), "test");
        adj.SetCheckIn(rec1.Id, rec1.CheckTime, "RH", "fijar entrada");
        adjustments.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<BranchId?>(), emp, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { adj });

        var res = await handler.Handle(new CorrectDevicePunchTimesCommand("DEV-1", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 5), MexicoZone, 60, "Reloj atrasado 1h", true), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Applied.Should().BeTrue();
        res.Value.CorrectionId.Should().NotBeNull();
        res.Value.Corrected.Should().Be(2);
        res.Value.Skipped.Should().Be(0);

        rec1.IsVoided.Should().BeTrue();
        rec2.IsVoided.Should().BeTrue();
        assignments.Verify(a => a.Remove(existingAssignment), Times.Once);
        corrections.Verify(c => c.AddAsync(It.IsAny<PunchTimeCorrection>(), It.IsAny<CancellationToken>()), Times.Once);
        adjustments.Verify(a => a.Update(adj), Times.Once);
        attendance.Verify(a => a.AddRangeAsync(It.Is<IEnumerable<AttendanceRecord>>(l => l.Count() == 2), It.IsAny<CancellationToken>()), Times.Once);
        consolidations.Verify(c => c.RequestRangesAsync(It.Is<IReadOnlyCollection<(EmployeeId, DateTime, DateTime)>>(r => r.Count == 1), It.IsAny<CancellationToken>()), Times.Once);
        wakeup.Verify(w => w.Signal(), Times.Once);
    }

    // ---------- QuarantinedPunchDecisionHandler tests ----------

    private static (
        QuarantinedPunchDecisionHandler Handler,
        Mock<IQuarantinedPunchRepository> Quarantine,
        AttendanceRecalculationHarness Harness,
        InMemoryPeriodClosureRepository Closures)
        CreateDecisionHandler(bool withClosures = true)
    {
        var harness = new AttendanceRecalculationHarness();
        var quarantine = new Mock<IQuarantinedPunchRepository>();
        var devices = new Mock<IDeviceRepository>();
        devices.Setup(r => r.GetByIdAsync(It.IsAny<DeviceId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Device.Create("DEV-1", "Reloj 1", "10.0.0.1", 4370, timeZoneId: UtcZone));
        var config = new Mock<ISystemConfigurationRepository>();
        config.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(SystemConfiguration.CreateDefault());

        var service = new PunchQuarantineService(quarantine.Object, harness.UnitOfWork, DefaultTimeNormalizer.Instance,
            timeProvider: new FixedTime(), devices: devices.Object, configuration: config.Object, records: harness.AttendanceRepository);

        var closuresRepo = new InMemoryPeriodClosureRepository();
        var closureService = withClosures ? new PeriodClosureService(closuresRepo) : null;

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUser.SetupGet(u => u.UserName).Returns("rh.operator");

        var handler = new QuarantinedPunchDecisionHandler(
            quarantine.Object, harness.AttendanceRepository, harness.UnitOfWork, DefaultTimeNormalizer.Instance,
            service, currentUser: currentUser.Object, closures: closureService);

        return (handler, quarantine, harness, closuresRepo);
    }

    [Fact]
    public async Task ReleaseSinglePunch_ValidationAndErrorPaths()
    {
        var (handler, quarantine, _, closures) = CreateDecisionHandler();
        var deviceId = DeviceId.From("DEV-1");

        // Not found
        quarantine.Setup(q => q.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((QuarantinedPunch?)null);
        (await handler.Handle(new ReleaseQuarantinedPunchCommand(Guid.NewGuid(), 0, "ok"), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        // Already resolved
        var discarded = QuarantinedPunch.Create("E1", deviceId, NowUtc.AddHours(-6), UtcZone, 1, 0, "ADMS", "test");
        discarded.Discard("admin", "falso");
        quarantine.Setup(q => q.GetByIdAsync(discarded.Id, It.IsAny<CancellationToken>())).ReturnsAsync(discarded);
        (await handler.Handle(new ReleaseQuarantinedPunchCommand(discarded.Id, 0, "ok"), CancellationToken.None))
            .Error.Should().Contain("ya fue resuelto");

        // Empty note
        var pending = QuarantinedPunch.Create("E1", deviceId, NowUtc.AddHours(-6), UtcZone, 1, 0, "ADMS", "test");
        quarantine.Setup(q => q.GetByIdAsync(pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        (await handler.Handle(new ReleaseQuarantinedPunchCommand(pending.Id, 0, "  "), CancellationToken.None))
            .Error.Should().Contain("motivo");

        // Impossible corrected time (far in the future)
        var futureRes = await handler.Handle(new ReleaseQuarantinedPunchCommand(pending.Id, 60 * 24 * 30, "corregir"), CancellationToken.None);
        futureRes.IsFailure.Should().BeTrue();
        futureRes.Error.Should().Contain("imposible");

        // Closed period
        var closedDay = NowUtc.Date.AddDays(-5);
        await closures.AddAsync(AttendancePeriodClosure.Close(closedDay.AddDays(-2), closedDay.AddDays(2), "RH", false));
        var closedPunch = QuarantinedPunch.Create("E1", deviceId, closedDay.AddHours(8), UtcZone, 1, 0, "ADMS", "test");
        quarantine.Setup(q => q.GetByIdAsync(closedPunch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(closedPunch);
        var closedRes = await handler.Handle(new ReleaseQuarantinedPunchCommand(closedPunch.Id, 0, "liberar"), CancellationToken.None);
        closedRes.IsFailure.Should().BeTrue();
        closedRes.Error.Should().Contain("cerrado");
    }

    [Fact]
    public async Task ReleaseSinglePunch_InsertsAndHandlesDuplicate()
    {
        var (handler, quarantine, harness, _) = CreateDecisionHandler(withClosures: false);
        var deviceId = DeviceId.From("DEV-1");
        var time = DateTime.SpecifyKind(NowUtc.Date.AddHours(8), DateTimeKind.Unspecified);

        var p1 = QuarantinedPunch.Create("E1", deviceId, time.AddHours(-1), UtcZone, 1, 0, "ADMS", "atrasado");
        quarantine.Setup(q => q.GetByIdAsync(p1.Id, It.IsAny<CancellationToken>())).ReturnsAsync(p1);

        var r1 = await handler.Handle(new ReleaseQuarantinedPunchCommand(p1.Id, 60, "Reloj atrasado 1h"), CancellationToken.None);
        r1.IsSuccess.Should().BeTrue();
        r1.Value.Should().Contain("Marcaje ingresado");
        p1.Status.Should().Be(QuarantineStatus.Released);
        harness.Store.Records.Should().HaveCount(1);

        // Second punch releasing to the same employee & timestamp -> duplicate
        var p2 = QuarantinedPunch.Create("E1", deviceId, time, UtcZone, 1, 0, "ADMS", "duplicado");
        quarantine.Setup(q => q.GetByIdAsync(p2.Id, It.IsAny<CancellationToken>())).ReturnsAsync(p2);

        var r2 = await handler.Handle(new ReleaseQuarantinedPunchCommand(p2.Id, 0, "Intentar liberar"), CancellationToken.None);
        r2.IsSuccess.Should().BeTrue();
        r2.Value.Should().Contain("Ya existía un marcaje");
        p2.Status.Should().Be(QuarantineStatus.Released);
    }

    [Fact]
    public async Task BulkRelease_HandlesEmptyNoOffsetImpossibleClosedReleasedAndDuplicate()
    {
        var (handler, quarantine, harness, closures) = CreateDecisionHandler();
        var deviceId = DeviceId.From("DEV-1");

        // Empty note
        (await handler.Handle(new ReleaseQuarantinedPunchesCommand("DEV-1", 0, " "), CancellationToken.None))
            .Error.Should().Contain("motivo");

        // No pending punches
        quarantine.Setup(q => q.GetPendingByDeviceAsync(deviceId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<QuarantinedPunch>());
        (await handler.Handle(new ReleaseQuarantinedPunchesCommand("DEV-1", 0, "liberar"), CancellationToken.None))
            .Error.Should().Contain("No hay marcajes pendientes");

        // Pre-existing record for duplicate check
        var existingTime = DateTime.SpecifyKind(NowUtc.Date.AddHours(9), DateTimeKind.Utc);
        harness.Store.Records.Add(AttendanceRecord.Create(EmployeeId.From("E2"), deviceId, existingTime,
            VerifyMethod.Fingerprint, CheckType.CheckIn, originalCheckTime: DateTime.SpecifyKind(existingTime, DateTimeKind.Unspecified), timeZoneId: UtcZone));

        // Close day 5 days ago
        var closedDay = NowUtc.Date.AddDays(-5);
        await closures.AddAsync(AttendancePeriodClosure.Close(closedDay.AddDays(-2), closedDay.AddDays(2), "RH", false));

        var pNoSuggestion = QuarantinedPunch.Create("E1", deviceId, NowUtc.Date.AddHours(7), UtcZone, 1, 0, "ADMS", "sin sugerencia");
        var pClosed = QuarantinedPunch.Create("E1", deviceId, closedDay.AddHours(8), UtcZone, 1, 0, "ADMS", "cerrado", suggestedOffsetMinutes: 0);
        var pValid = QuarantinedPunch.Create("E1", deviceId, NowUtc.Date.AddHours(7.5), UtcZone, 1, 0, "ADMS", "atrasado", suggestedOffsetMinutes: 60);
        var pDup = QuarantinedPunch.Create("E2", deviceId, NowUtc.Date.AddHours(8), UtcZone, 1, 0, "ADMS", "atrasado", suggestedOffsetMinutes: 60);

        quarantine.Setup(q => q.GetPendingByDeviceAsync(deviceId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { pNoSuggestion, pClosed, pValid, pDup });

        var res = await handler.Handle(new ReleaseQuarantinedPunchesCommand("DEV-1", null, "Liberación masiva"), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Released.Should().Be(1);
        res.Value.Duplicates.Should().Be(1);
        res.Value.Skipped.Should().Be(2);
        res.Value.Errors.Should().ContainSingle(e => e.Contains("cerrado"));
        pValid.Status.Should().Be(QuarantineStatus.Released);
        pDup.Status.Should().Be(QuarantineStatus.Released);
        pNoSuggestion.Status.Should().Be(QuarantineStatus.Pending);
    }

    [Fact]
    public async Task DiscardQuarantinedPunch_NotFoundAlreadyResolvedAndSuccess()
    {
        var (handler, quarantine, _, _) = CreateDecisionHandler();
        var deviceId = DeviceId.From("DEV-1");

        quarantine.Setup(q => q.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((QuarantinedPunch?)null);
        (await handler.Handle(new DiscardQuarantinedPunchCommand(Guid.NewGuid(), "prueba"), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        var punch = QuarantinedPunch.Create("E1", deviceId, new DateTime(2026, 6, 15, 8, 0, 0), UtcZone, 1, 0, "ADMS", "ruido");
        quarantine.Setup(q => q.GetByIdAsync(punch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(punch);

        (await handler.Handle(new DiscardQuarantinedPunchCommand(punch.Id, "Marcaje erróneo"), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        punch.Status.Should().Be(QuarantineStatus.Discarded);

        // Discarding again throws DomainException -> Failure
        (await handler.Handle(new DiscardQuarantinedPunchCommand(punch.Id, "Otra vez"), CancellationToken.None))
            .IsFailure.Should().BeTrue();
    }
}
