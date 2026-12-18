using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.RecordAttendance;
using AttendanceSystem.Application.Features.Attendance.Decisions;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceLogs;
using AttendanceSystem.Application.Features.Attendance.Queries.GetExternalAttendanceLogs;
using AttendanceSystem.Application.Features.Reports;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Attendance;

public class MutationCoverageApplicationTests
{
    private static readonly DateTime Monday = new(2026, 10, 19);

    [Fact]
    public async Task GetExternalAttendanceLogs_HandlesReversedDates_Empty_Status_DeviceSerial_AndNullSource()
    {
        var extBranch = Branch.Create("B01", "Sucursal Norte", "Dir", isExternal: true);
        var extEmp = ExternalEmployee.Create(extBranch.Id, "123", "Carlos", "Mendez");
        var device = Device.Create("DEV-1", "Reloj Principal", "192.168.1.10", 4370, serialNumber: "SN-999");

        var utc1 = new DateTime(2026, 10, 19, 15, 0, 0, DateTimeKind.Utc);
        var logBySerial = ExternalAttendanceLog.Create("B01", "123", utc1, VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id, "SN-999");
        var logNullDevice = ExternalAttendanceLog.Create("B02", "456", utc1.AddHours(1), 999, CheckType.CheckOut.Id, null);
        logNullDevice.MarkAsTransferred();

        var logRepo = new Mock<IExternalAttendanceLogRepository>();
        logRepo.Setup(r => r.QueryAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, ExternalLogStatus.Pending, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ExternalAttendanceLog>());
        logRepo.Setup(r => r.QueryAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { logBySerial, logNullDevice });

        var empRepo = new Mock<IExternalEmployeeRepository>();
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { extEmp });
        var branchRepo = new Mock<IBranchRepository>();
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { extBranch });
        var deviceRepo = new Mock<IDeviceRepository>();
        deviceRepo.Setup(r => r.GetAllDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { device });

        var tzNorm = new Mock<ITimeNormalizer>();
        tzNorm.Setup(t => t.ToUtc(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string>((d, _) => DateTime.SpecifyKind(d.AddHours(6), DateTimeKind.Utc));
        tzNorm.Setup(t => t.ToCivilTime(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string>((d, _) => DateTime.SpecifyKind(d.AddHours(-6), DateTimeKind.Unspecified));

        var handler = new GetExternalAttendanceLogsQueryHandler(
            logRepo.Object, empRepo.Object, branchRepo.Object, deviceRepo.Object, tzNorm.Object);

        // Empty result with status filter
        var empty = await handler.Handle(new GetExternalAttendanceLogsQuery(Monday, Monday, null, null, 1), CancellationToken.None);
        empty.Should().BeEmpty();

        // Reversed dates (EndDate < StartDate) still work and enrich device by serial + null source -> "—"
        var all = await handler.Handle(new GetExternalAttendanceLogsQuery(Monday.AddDays(2), Monday), CancellationToken.None);
        all.Should().HaveCount(2);
        all[0].DeviceName.Should().Be("Reloj Principal");
        all[0].StatusName.Should().Be("Pendiente");
        all[0].TransferredAt.Should().BeNull();

        all[1].BranchName.Should().Be("B02");
        all[1].DeviceName.Should().Be("—");
        all[1].VerifyMethod.Should().Be("Otro");
        all[1].TransferredAt.Should().NotBeNull();

        // Filter by full clock ID (BranchCode + EmployeeId)
        var byClockId = await handler.Handle(new GetExternalAttendanceLogsQuery(Monday, Monday, EmployeeSearch: "b01123"), CancellationToken.None);
        byClockId.Should().ContainSingle(x => x.EmployeeId == "123");
    }

    [Fact]
    public async Task GetAttendanceLogs_MapsSplitShift_AllTempExitStatuses_Returns_AndPerExitNotes()
    {
        var branch = Branch.Create("A01", "Matriz", "Dir");
        var dept = Department.Create("TI", "TI");
        var pos = Position.Create("Dev", "Dev", 10000m);
        var splitShift = Shift.Create("Partido", new TimeSpan(8, 0, 0), 10, new TimeSpan(4, 0, 0), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0));
        var emp = Employee.Create(EmployeeId.From("10"), "Juan", "Perez", null, null, Monday.AddDays(-10), Gender.Male,
            branch.Id, dept.Id, pos.Id, ShiftType.Partido, splitShift.Id);
        var devId = DeviceId.From("D1");

        AttendanceRecord MakeRec(DateTime civil) => AttendanceRecord.Create(
            emp.Id, devId, DateTime.SpecifyKind(civil.AddHours(6), DateTimeKind.Utc), VerifyMethod.Fingerprint, CheckType.CheckIn,
            workDate: DateOnly.FromDateTime(civil), originalCheckTime: civil, timeZoneId: "America/Mexico_City");

        var rIn = MakeRec(Monday.AddHours(8));
        var rExitLunch = MakeRec(Monday.AddHours(10));
        var rRetLunch = MakeRec(Monday.AddHours(10.5));
        var rExitPaid = MakeRec(Monday.AddHours(11));
        var rRetPaid = MakeRec(Monday.AddHours(11.5));
        var rExitUnpaid = MakeRec(Monday.AddHours(12));
        var rExitDismissed = MakeRec(Monday.AddHours(12.5));
        var rB1Out = MakeRec(Monday.AddHours(13));
        var rB2In = MakeRec(Monday.AddHours(14));
        var rOut = MakeRec(Monday.AddHours(18));

        var daily = DailyAttendance.Create(emp.Id, Monday, splitShift, rIn.CheckTime, rOut.CheckTime, checkInRecordId: rIn.Id, checkOutRecordId: rOut.Id);
        daily.SetBlock1CheckOut(rB1Out.CheckTime, rB1Out.Id);
        daily.SetBlock2CheckIn(rB2In.CheckTime, rB2In.Id);
        daily.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(rExitLunch.Id.Value, Monday.AddHours(10), Monday.AddHours(10.5), 30, TemporaryExitStatus.Lunch, true),
            new TemporaryExit(rExitPaid.Id.Value, Monday.AddHours(11), Monday.AddHours(11.5), 30, TemporaryExitStatus.Pending),
            new TemporaryExit(rExitUnpaid.Id.Value, Monday.AddHours(12), Monday.AddHours(12.25), 15, TemporaryExitStatus.Pending),
            new TemporaryExit(rExitDismissed.Id.Value, Monday.AddHours(12.5), Monday.AddHours(12.6), 6, TemporaryExitStatus.Pending)
        }, paidLunchMinutes: 30);

        var adj = AttendanceAdjustment.Create(emp.Id, Monday, "rh");
        adj.ClassifyExit(rExitPaid.Id.Value, TemporaryExitStatus.ApprovedPaid, "rh", "Cita");
        adj.ClassifyExit(rExitUnpaid.Id.Value, TemporaryExitStatus.ApprovedUnpaid, "rh", "Banco");
        adj.ClassifyExit(rExitDismissed.Id.Value, TemporaryExitStatus.Dismissed, "rh", "Error");
        daily.ApplyAdjustment(adj);

        var attRepo = new Mock<IAttendanceRepository>();
        attRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rIn, rExitLunch, rRetLunch, rExitPaid, rRetPaid, rExitUnpaid, rExitDismissed, rB1Out, rB2In, rOut });
        var dailyRepo = new Mock<IDailyAttendanceRepository>();
        dailyRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DailyAttendance> { daily });
        var empRepo = new Mock<IEmployeeRepository>();
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp });
        var devRepo = new Mock<IDeviceRepository>();
        devRepo.Setup(r => r.GetAllDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Device>());
        var adjRepo = new Mock<IAttendanceAdjustmentRepository>();
        adjRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { adj });
        var shiftRepo = new Mock<IShiftRepository>();
        shiftRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { splitShift });

        var handler = new GetAttendanceLogsQueryHandler(
            attRepo.Object, dailyRepo.Object, empRepo.Object, devRepo.Object, shiftRepo.Object, adjRepo.Object);

        var rows = (await handler.Handle(new GetAttendanceLogsQuery(Monday, "10"), CancellationToken.None)).ToList();

        rows.Single(r => r.Id == rIn.Id.Value).EntryType.Should().Be("Entrada B1");
        rows.Single(r => r.Id == rB1Out.Id.Value).EntryType.Should().Be("Salida B1");
        rows.Single(r => r.Id == rB2In.Id.Value).EntryType.Should().Be("Entrada B2");
        rows.Single(r => r.Id == rOut.Id.Value).EntryType.Should().Be("Salida B2");
        rows.Single(r => r.Id == rExitLunch.Id.Value).EntryType.Should().Be("Comida (30 min)");
        rows.Single(r => r.Id == rRetLunch.Id.Value).EntryType.Should().Be("Regreso de comida");
        rows.Single(r => r.Id == rExitPaid.Id.Value).EntryType.Should().Be("Salida con goce (30 min)");
        rows.Single(r => r.Id == rExitPaid.Id.Value).TemporaryExitNote.Should().Be("Cita");
        rows.Single(r => r.Id == rRetPaid.Id.Value).EntryType.Should().Be("Regreso de salida");
        rows.Single(r => r.Id == rExitUnpaid.Id.Value).EntryType.Should().Be("Salida sin goce (15 min)");
        rows.Single(r => r.Id == rExitUnpaid.Id.Value).TemporaryExitNote.Should().Be("Banco");
        rows.Single(r => r.Id == rExitDismissed.Id.Value).EntryType.Should().Be("Salida error (6 min)");
    }

    [Fact]
    public async Task ClassifyTemporaryExit_RejectsNonExitRecordId_WhenDailyRepositoryProvided()
    {
        var adjRepo = new Mock<IAttendanceAdjustmentRepository>();
        var consolidationRepo = new Mock<IAttendanceConsolidationRepository>();
        var wakeup = new Mock<IConsolidationWakeup>();
        var uow = new Mock<IUnitOfWork>();
        var lockSvc = new Mock<IAttendanceCalculationLockService>();
        var sender = new Mock<ISender>();
        var dailyRepo = new Mock<IDailyAttendanceRepository>();

        var daily = DailyAttendance.Create(EmployeeId.From("10"), Monday, null, Monday.AddHours(8), Monday.AddHours(17));
        dailyRepo.Setup(r => r.GetByEmployeeAndDateAsync(EmployeeId.From("10"), Monday, It.IsAny<CancellationToken>()))
            .ReturnsAsync(daily);

        var decisions = new AttendanceDecisionService(
            adjRepo.Object, consolidationRepo.Object, wakeup.Object, uow.Object, lockSvc.Object, sender.Object,
            NullLogger<AttendanceDecisionService>.Instance);
        var handler = new ClassifyTemporaryExitCommandHandler(decisions, dailyRepo.Object);

        var invalid = await handler.Handle(
            new ClassifyTemporaryExitCommand("10", DateOnly.FromDateTime(Monday), Guid.NewGuid(), TemporaryExitStatus.ApprovedPaid, "Motivo"),
            CancellationToken.None);

        invalid.IsFailure.Should().BeTrue();
        invalid.Error.Should().Contain("no corresponde a una salida temporal");
    }

    [Fact]
    public async Task RecordAttendanceCommand_HandlesNonCloudDevice_ExplicitTimeZone_AndDomainException()
    {
        var attRepo = new Mock<IAttendanceRepository>();
        attRepo.Setup(r => r.GetByIdentitiesAsync(It.IsAny<IReadOnlyCollection<(EmployeeId, DateTime)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceRecord>());
        var uow = new Mock<IUnitOfWork>();
        var tzNorm = new Mock<ITimeNormalizer>();
        var utc = new DateTime(2026, 10, 19, 14, 0, 0, DateTimeKind.Utc);
        tzNorm.Setup(t => t.ToUtc(It.IsAny<DateTime>(), It.IsAny<string>())).Returns(utc);
        tzNorm.Setup(t => t.ToWorkDate(utc, It.IsAny<string>())).Returns(new DateOnly(2026, 10, 19));
        tzNorm.Setup(t => t.ToCivilTime(utc, It.IsAny<string>())).Returns(Monday.AddHours(8));

        var tzResolver = new Mock<IAuthoritativeTimeZoneResolver>();
        tzResolver.Setup(r => r.ResolveForDeviceAsync(DeviceId.From("DEV1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync("America/Mexico_City");

        var handler = new RecordAttendanceCommandHandler(
            attRepo.Object, uow.Object, tzNorm.Object, tzResolver.Object, NullLogger<RecordAttendanceCommandHandler>.Instance);

        var okDevice = await handler.Handle(
            new RecordAttendanceCommand("10", "DEV1", Monday.AddHours(8), VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id),
            CancellationToken.None);
        okDevice.IsSuccess.Should().BeTrue();
        tzResolver.Verify(r => r.ResolveForDeviceAsync(DeviceId.From("DEV1"), It.IsAny<CancellationToken>()), Times.Once);

        var okExplicitTz = await handler.Handle(
            new RecordAttendanceCommand("10", "DEV1", utc, VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id, TimeZoneId: "America/Cancun"),
            CancellationToken.None);
        okExplicitTz.IsSuccess.Should().BeTrue();

        var invalid = await handler.Handle(
            new RecordAttendanceCommand("", "DEV1", utc, VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id),
            CancellationToken.None);
        invalid.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AttendanceCardObservations_CoversSplitBlock1InAndBlock2Out_AndSkipsPreservado()
    {
        var day = new AttendanceReportViewDto
        {
            Date = Monday,
            ShiftType = ShiftType.Partido,
            MissingCheckIn = true,
            MissingCheckOut = true,
            TemporaryExits = new[]
            {
                new TemporaryExitDto(Guid.NewGuid(), Monday.AddHours(10), Monday.AddHours(10.5), 30, TemporaryExitStatus.ApprovedPaid, false, "Preservado")
            }
        };

        AttendanceCardObservations.For(day, CardObservationKinds.All).Should().Equal(
            "Sin entrada (bloque 1)",
            "Sin salida (bloque 2)",
            "Salida temporal 10:00–10:30 (30 min) — permiso con goce");
    }

    [Fact]
    public async Task GetAttendanceReport_FiltersEmployee_MapsCatalogs_Revisions_AndExitNotes()
    {
        var branch = Branch.Create("A01", "Matriz", "Dir");
        var dept = Department.Create("Ventas", "Ventas");
        var pos = Position.Create("Asesor", "Asesor", 12000m);
        var emp = Employee.Create(EmployeeId.From("20"), "Ana", "Gomez", null, null, Monday.AddDays(-10), Gender.Female,
            branch.Id, dept.Id, pos.Id, ShiftType.Matutino);

        var exitId = Guid.NewGuid();
        var daily = DailyAttendance.Create(emp.Id, Monday, null, Monday.AddHours(8), Monday.AddHours(17));
        daily.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(exitId, Monday.AddHours(10), Monday.AddHours(10.5), 30, TemporaryExitStatus.Pending)
        }, paidLunchMinutes: 0);
        var adj = AttendanceAdjustment.Create(emp.Id, Monday, "rh");
        adj.ClassifyExit(exitId, TemporaryExitStatus.ApprovedPaid, "rh", "Médico");
        daily.ApplyAdjustment(adj);

        var dailyRepo = new Mock<IDailyAttendanceRepository>();
        dailyRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DailyAttendance> { daily });
        var empRepo = new Mock<IEmployeeRepository>();
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp });
        var branchRepo = new Mock<IBranchRepository>();
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { branch });
        var deptRepo = new Mock<IDepartmentRepository>();
        deptRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { dept });
        var posRepo = new Mock<IPositionRepository>();
        posRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { pos });
        var cfgRepo = new Mock<ISystemConfigurationRepository>();
        var adjRepo = new Mock<IAttendanceAdjustmentRepository>();
        adjRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), null, emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { adj });

        var handler = new GetAttendanceReportQueryHandler(
            dailyRepo.Object, empRepo.Object, branchRepo.Object, deptRepo.Object, posRepo.Object, cfgRepo.Object, adjRepo.Object);

        var rows = (await handler.Handle(new GetAttendanceReportQuery(Monday, Monday, EmployeeId: "20"), CancellationToken.None)).ToList();

        rows.Should().ContainSingle();
        rows[0].BranchName.Should().Be("Matriz");
        rows[0].DepartmentName.Should().Be("Ventas");
        rows[0].PositionName.Should().Be("Asesor");
        rows[0].AdjustmentRevision.Should().Be(1);
        rows[0].TemporaryExits.Should().ContainSingle(e => e.Note == "Médico");
    }
}
