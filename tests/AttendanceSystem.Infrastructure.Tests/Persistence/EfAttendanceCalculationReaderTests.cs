using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Queries;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class EfAttendanceCalculationReaderTests
{
    private static AttendanceDbContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"CalcReader_{Guid.NewGuid()}")
            .Options;
        return new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
    }

    [Fact]
    public async Task Reader_LoadsEmployeesWindowRecordsAndDailies()
    {
        await using var ctx = CreateContext();
        var branchId = BranchId.From(Guid.NewGuid());
        var deptId = DepartmentId.From(Guid.NewGuid());
        var posId = PositionId.From(Guid.NewGuid());
        var emp1Id = EmployeeId.From("100");
        var emp2Id = EmployeeId.From("200");

        var emp1 = Employee.Create(emp1Id, "Ana", "Lopez", "a@b.com", null, new DateTime(2025, 1, 1), Gender.Female, branchId, deptId, posId, ShiftType.Matutino);
        var emp2 = Employee.Create(emp2Id, "Luis", "Perez", "l@b.com", null, new DateTime(2025, 1, 1), Gender.Male, BranchId.From(Guid.NewGuid()), deptId, posId, ShiftType.Matutino);

        var day = new DateTime(2026, 10, 5);
        var daily = DailyAttendance.Create(emp1Id, day, null, day.AddHours(8), day.AddHours(16));
        var roster = ShiftRoster.Create(emp1Id, day, ShiftId.From(Guid.NewGuid()), false, "note");
        var rec = AttendanceRecord.Create(emp1Id, DeviceId.From("D1"), day.AddHours(8), VerifyMethod.Fingerprint, CheckType.CheckIn);

        ctx.Employees.AddRange(emp1, emp2);
        ctx.DailyAttendances.Add(daily);
        ctx.Set<ShiftRoster>().Add(roster);
        ctx.AttendanceRecords.Add(rec);
        await ctx.SaveChangesAsync();

        var sut = new EfAttendanceCalculationReader(ctx);

        var activeAll = await sut.GetEmployeesActiveDuringAsync(day, day.AddDays(1), branchId, null, new[] { emp1Id, emp2Id }, CancellationToken.None);
        activeAll.Should().ContainSingle(e => e.Id == emp1Id);

        var activeSingle = await sut.GetEmployeesActiveDuringAsync(day, day.AddDays(1), null, emp1Id, null, CancellationToken.None);
        activeSingle.Should().ContainSingle(e => e.Id == emp1Id);

        var window = await sut.LoadWindowAsync(new[] { emp1Id }, day, day.AddDays(1), CancellationToken.None);
        window.Dailies.Should().HaveCount(1);
        window.Rosters.Should().HaveCount(1);
        window.Records.Should().HaveCount(1);

        (await sut.GetRecordsByIdsAsync(Array.Empty<AttendanceRecordId>(), CancellationToken.None)).Should().BeEmpty();
        (await sut.GetRecordsByIdsAsync(new[] { rec.Id }, CancellationToken.None)).Should().ContainSingle(r => r.Id == rec.Id);

        var dailies = await sut.GetDailiesAsync(new[] { emp1Id }, day, day.AddDays(1), CancellationToken.None);
        dailies.Should().ContainSingle();
    }
}
