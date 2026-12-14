using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class RepositoriesInMemoryTests
{
    private static AttendanceDbContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"RepoTests_{Guid.NewGuid()}")
            .Options;
        return new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
    }

    [Fact]
    public async Task ShiftRosterRepository_CoversAllCrudAndQueryMethods()
    {
        await using var ctx = CreateContext();
        var repo = new ShiftRosterRepository(ctx);
        var branchId = BranchId.From(Guid.NewGuid());
        var empId = EmployeeId.From("100");
        var shiftId = ShiftId.From(Guid.NewGuid());
        var day = new DateTime(2026, 10, 5);

        ctx.Employees.Add(Employee.Create(empId, "Ana", "Lopez", "a@b.com", null, day.AddYears(-1), Gender.Female,
            branchId, DepartmentId.From(Guid.NewGuid()), PositionId.From(Guid.NewGuid()), ShiftType.Rotativo));

        var r1 = ShiftRoster.Create(empId, day, shiftId, false, "n1");
        var r2 = ShiftRoster.Create(empId, day.AddDays(1), null, true, "rest");
        await repo.AddAsync(r1);
        await repo.AddRangeAsync(new[] { r2 });
        await ctx.SaveChangesAsync();

        (await repo.GetByIdAsync(r1.Id)).Should().NotBeNull();
        (await repo.GetByEmployeeAndDateAsync(empId, day)).Should().NotBeNull();
        (await repo.GetByDateRangeAsync(day, day.AddDays(2), employeeId: empId)).Should().HaveCount(2);
        (await repo.GetByDateRangeAsync(day, day.AddDays(2), branchId: branchId)).Should().HaveCount(2);
        (await repo.GetByEmployeeAsync(empId, day, day.AddDays(2))).Should().HaveCount(2);
        (await repo.GetAllAsync()).Should().HaveCount(2);
        (await repo.GetEmployeeIdsWithRosterAsync()).Should().ContainSingle(id => id == empId);
        (await repo.CountByShiftAsync(shiftId)).Should().Be(1);

        r1.Update(shiftId, false, "updated");
        await repo.UpdateAsync(r1);
        await ctx.SaveChangesAsync();

        repo.Remove(r1);
        repo.RemoveRange(new[] { r2 });
        await ctx.SaveChangesAsync();
        (await repo.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AttendanceAdjustmentRepository_CoversAllCrudQueriesAndHistory()
    {
        await using var ctx = CreateContext();
        var repo = new AttendanceAdjustmentRepository(ctx);
        var branchId = BranchId.From(Guid.NewGuid());
        var empId = EmployeeId.From("200");
        var shiftId = ShiftId.From(Guid.NewGuid());
        var day = new DateTime(2026, 10, 5);

        ctx.Employees.Add(Employee.Create(empId, "Luis", "Perez", "l@b.com", null, day.AddYears(-1), Gender.Male,
            branchId, DepartmentId.From(Guid.NewGuid()), PositionId.From(Guid.NewGuid()), ShiftType.Matutino));

        var adj = AttendanceAdjustment.Create(empId, day, "admin");
        adj.SetShiftOverride(shiftId, "override", "admin");
        await repo.AddAsync(adj);
        var hist = AttendanceAdjustmentHistory.Event(empId, day, "ShiftOverride", "old", "new", "reason", "admin");
        await repo.AddHistoryAsync(hist);
        await ctx.SaveChangesAsync();

        (await repo.GetByEmployeeAndDateAsync(empId, day)).Should().NotBeNull();
        (await repo.GetByDateRangeAsync(day, day.AddDays(1), branchId, empId)).Should().ContainSingle();
        (await repo.CountByShiftOverrideAsync(shiftId)).Should().Be(1);
        (await repo.GetHistoryAsync(empId, day)).Should().ContainSingle();

        repo.Update(adj);
        repo.Remove(adj);
        await ctx.SaveChangesAsync();
        (await repo.GetByEmployeeAndDateAsync(empId, day)).Should().BeNull();
    }

    [Fact]
    public async Task ExternalAttendanceLogRepository_CoversAllMethods()
    {
        await using var ctx = CreateContext();
        var repo = new ExternalAttendanceLogRepository(ctx);
        var now = DateTime.UtcNow;

        var log1 = ExternalAttendanceLog.Create("A01", "10", now, 1, 0, "D1");
        var log2 = ExternalAttendanceLog.Create("A01", "11", now.AddMinutes(5), 1, 0, "D1");
        log2.MarkAsFailed("err");

        await repo.AddAsync(log1);
        await repo.AddAsync(log2);
        await ctx.SaveChangesAsync();

        (await repo.GetByIdAsync(log1.Id)).Should().NotBeNull();
        (await repo.GetPendingOrFailedLogsAsync(10)).Should().HaveCount(2);
        (await repo.GetRecentLogsAsync(10)).Should().HaveCount(2);

        (await repo.ExcludeAlreadyStoredAsync(Array.Empty<ExternalAttendanceLog>())).Should().BeEmpty();
        var dup = ExternalAttendanceLog.Create("A01", "10", now, 1, 0, "D1");
        var fresh = ExternalAttendanceLog.Create("A01", "12", now.AddMinutes(10), 1, 0, "D1");
        var filtered = await repo.ExcludeAlreadyStoredAsync(new[] { dup, fresh });
        filtered.Should().ContainSingle(x => x.EmployeeId == "12");

        log1.MarkAsTransferred();
        await repo.UpdateAsync(log1);
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task ExternalEmployeeRepository_CoversAllMethods()
    {
        await using var ctx = CreateContext();
        var repo = new ExternalEmployeeRepository(ctx);
        var branchId = BranchId.From(Guid.NewGuid());

        var ext = ExternalEmployee.Create(branchId, "001", "Carlos", "Ruiz", "c@r.com", null, null, null);
        repo.Add(ext);
        await ctx.SaveChangesAsync();

        (await repo.GetAllAsync()).Should().ContainSingle();
        (await repo.GetByIdAsync(ext.Id)).Should().NotBeNull();
        (await repo.GetByBranchAsync(branchId)).Should().ContainSingle();
        (await repo.GetByBranchAndEmployeeNumberAsync(branchId, "001")).Should().NotBeNull();
        (await repo.ExistsInBranchAsync(branchId, "001")).Should().BeTrue();
        (await repo.ExistsInBranchAsync(branchId, "001", excludeId: ext.Id)).Should().BeFalse();

        ext.Update(branchId, "001", "Carlos", "Ruiz M", null, null, null, null, EmployeeStatus.Alta, null);
        repo.Update(ext);
        await ctx.SaveChangesAsync();

        repo.Delete(ext);
        await ctx.SaveChangesAsync();
        (await repo.GetAllAsync()).Should().BeEmpty();
    }
}
