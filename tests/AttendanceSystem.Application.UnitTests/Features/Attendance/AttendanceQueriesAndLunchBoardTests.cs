using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceByDownloadLog;
using AttendanceSystem.Application.Features.Attendance.Queries.GetEmployeeAttendance;
using AttendanceSystem.Application.Features.Attendance.Queries.GetLunchBoard;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Attendance;

public class AttendanceQueriesAndLunchBoardTests
{
    [Fact]
    public async Task GetLunchBoard_EmptyAndActiveEmployeesWithRegularMixedAndRosterShifts()
    {
        var recordsRepo = new Mock<IAttendanceRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var deptRepo = new Mock<IDepartmentRepository>();
        var shiftRepo = new Mock<IShiftRepository>();
        var rosterRepo = new Mock<IShiftRosterRepository>();
        var deviceRepo = new Mock<IDeviceRepository>();
        var configRepo = new Mock<ISystemConfigurationRepository>();

        var config = SystemConfiguration.CreateDefault();
        configRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var handler = new GetLunchBoardQueryHandler(
            recordsRepo.Object, empRepo.Object, branchRepo.Object, deptRepo.Object,
            shiftRepo.Object, rosterRepo.Object, deviceRepo.Object, configRepo.Object,
            DefaultTimeNormalizer.Instance);

        // 1. No punches -> empty
        recordsRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<EmployeeId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceRecord>());
        (await handler.Handle(new GetLunchBoardQuery(), CancellationToken.None)).Should().BeEmpty();

        // 2. Active employee on break right now (using UTC branch so DateTime.UtcNow == nowCivil)
        var nowUtc = DateTime.UtcNow;
        var branch = Branch.Create("B01", "Central", null, timeZoneId: "UTC");
        var dept = Department.Create("Produccion", null);
        var device = Device.Create("DEV-1", "Reloj Comedor", "10.0.0.1", 4370, timeZoneId: "UTC");
        var baseShift = Shift.Create("Matutino", TimeSpan.FromHours(0), 10, TimeSpan.FromHours(23), ShiftType.Matutino);
        var mixedShift = Shift.Create("Mixto", TimeSpan.FromHours(0), 10, TimeSpan.FromHours(23), ShiftType.Mixto,
            Enum.GetValues<DayOfWeek>().Select(d => ShiftDay.ForShift(d, baseShift)));

        var emp1 = Employee.Create(EmployeeId.From("E1"), "Ana", "Lopez", "a@t.com", null,
            nowUtc.Date.AddYears(-1), Gender.Female, branch.Id, dept.Id, PositionId.CreateNew(),
            ShiftType.Mixto, mixedShift.Id);
        var emp2 = Employee.Create(EmployeeId.From("E2"), "Luis", "Baja", "l@t.com", null,
            nowUtc.Date.AddYears(-1), Gender.Male, branch.Id, dept.Id, PositionId.CreateNew(),
            ShiftType.Rotativo, null);
        emp2.Terminate(nowUtc.Date.AddDays(-10));

        // Punch 1: check-in 3 hours ago, Punch 2: BreakStart 20 min ago (clearly in lunch!)
        var checkInUtc = nowUtc.AddHours(-3);
        var breakStartUtc = nowUtc.AddMinutes(-20);
        var r1 = AttendanceRecord.Create(emp1.Id, device.Id, checkInUtc, VerifyMethod.Fingerprint, CheckType.CheckIn,
            originalCheckTime: DateTime.SpecifyKind(checkInUtc, DateTimeKind.Unspecified), timeZoneId: "UTC");
        var r2 = AttendanceRecord.Create(emp1.Id, device.Id, breakStartUtc, VerifyMethod.Fingerprint, CheckType.BreakStart,
            originalCheckTime: DateTime.SpecifyKind(breakStartUtc, DateTimeKind.Unspecified), timeZoneId: "UTC");
        var rInactive = AttendanceRecord.Create(emp2.Id, device.Id, breakStartUtc, VerifyMethod.Fingerprint, CheckType.BreakStart,
            originalCheckTime: DateTime.SpecifyKind(breakStartUtc, DateTimeKind.Unspecified), timeZoneId: "UTC");

        recordsRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<EmployeeId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { r1, r2, rInactive });

        // First test: no matching employees -> empty
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Employee>());
        (await handler.Handle(new GetLunchBoardQuery(), CancellationToken.None)).Should().BeEmpty();

        // Now with employees, branches, depts, shifts, devices, rosters
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp1, emp2 });
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { branch });
        deptRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { dept });
        shiftRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { baseShift, mixedShift });
        deviceRepo.Setup(r => r.GetAllDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { device });
        rosterRepo.Setup(r => r.GetByDateRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<BranchId?>(), It.IsAny<EmployeeId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ShiftRoster>());

        var board = await handler.Handle(new GetLunchBoardQuery(), CancellationToken.None);

        board.Should().ContainSingle();
        board[0].EmployeeId.Should().Be("E1");
        board[0].EmployeeName.Should().Be("Ana Lopez");
        board[0].BranchName.Should().Be("Central");
        board[0].DepartmentName.Should().Be("Produccion");
        board[0].ShiftName.Should().Be("Matutino");
        board[0].DeviceName.Should().Be("Reloj Comedor");
    }

    [Fact]
    public async Task GetAttendanceByDownloadLog_EmptyAndPopulated()
    {
        var attRepo = new Mock<IAttendanceRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var devRepo = new Mock<IDeviceRepository>();
        var handler = new GetAttendanceByDownloadLogQueryHandler(attRepo.Object, empRepo.Object, devRepo.Object);

        var logId = DownloadLogId.From(Guid.NewGuid());
        attRepo.Setup(r => r.GetByDownloadLogIdAsync(logId, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<AttendanceRecord>());
        (await handler.Handle(new GetAttendanceByDownloadLogQuery(logId), CancellationToken.None)).Should().BeEmpty();

        var emp = Employee.Create(EmployeeId.From("E1"), "Ana", "Lopez", "a@t.com", null,
            new DateTime(2024, 1, 1), Gender.Female, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Matutino, null);
        var dev = Device.Create("DEV-1", "Reloj 1", "10.0.0.1", 4370);
        var rec1 = AttendanceRecord.Create(emp.Id, dev.Id, new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc), VerifyMethod.Fingerprint, CheckType.CheckIn);
        var rec2 = AttendanceRecord.Create(EmployeeId.From("E99"), DeviceId.From("DEV-99"), new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc), VerifyMethod.Fingerprint, CheckType.CheckOut);

        attRepo.Setup(r => r.GetByDownloadLogIdAsync(logId, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { rec1, rec2 });
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp });
        devRepo.Setup(r => r.GetAllDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { dev });

        var list = (await handler.Handle(new GetAttendanceByDownloadLogQuery(logId), CancellationToken.None)).ToList();
        list.Should().HaveCount(2);
        list[0].EmployeeName.Should().Be("Ana Lopez");
        list[0].DeviceName.Should().Be("Reloj 1");
        list[1].EmployeeName.Should().Be("E99");
        list[1].DeviceName.Should().Be("DEV-99");
    }

    [Fact]
    public async Task GetEmployeeAttendance_WithAndWithoutEmployeeId()
    {
        var attRepo = new Mock<IAttendanceRepository>();
        var handler = new GetEmployeeAttendanceQueryHandler(attRepo.Object);

        var rec = AttendanceRecord.Create(EmployeeId.From("E1"), DeviceId.From("DEV-1"),
            new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc), VerifyMethod.Fingerprint, CheckType.CheckIn);

        var start = new DateOnly(2026, 6, 1);
        var end = new DateOnly(2026, 6, 5);

        attRepo.Setup(r => r.GetByDateRangeAsync(start, end, EmployeeId.From("E1"), It.IsAny<CancellationToken>())).ReturnsAsync(new[] { rec });
        var withEmp = await handler.Handle(new GetEmployeeAttendanceQuery("E1", start, end), CancellationToken.None);
        withEmp.IsSuccess.Should().BeTrue();
        withEmp.Value.Should().ContainSingle().Which.EmployeeId.Should().Be("E1");

        attRepo.Setup(r => r.GetByDateRangeAsync(start, end, null, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { rec });
        var allEmps = await handler.Handle(new GetEmployeeAttendanceQuery("", start, end), CancellationToken.None);
        allEmps.IsSuccess.Should().BeTrue();
        allEmps.Value.Should().ContainSingle();
    }
}
