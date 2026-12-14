using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Aggregates.SystemAlertAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Queries;
using AttendanceSystem.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class RemainingRepositoriesAndQueriesTests
{
    private static AttendanceDbContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"RemRepos_{Guid.NewGuid()}")
            .Options;
        return new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
    }

    [Fact]
    public async Task DownloadLogRepository_CoversAllMethods()
    {
        await using var ctx = CreateContext();
        var repo = new DownloadLogRepository(ctx);
        var devId = DeviceId.From("D1");
        var log = DownloadLog.Create(devId, DownloadType.Manual, "u1", "Admin");

        await repo.AddAsync(log);
        await ctx.SaveChangesAsync();

        (await repo.GetByIdAsync(log.Id)).Should().NotBeNull();
        (await repo.GetAllAsync()).Should().ContainSingle();
        (await repo.GetByDeviceIdAsync(devId)).Should().ContainSingle();
        (await repo.GetByDateRangeAsync(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1))).Should().ContainSingle();
        (await repo.GetRecentAsync(10)).Should().ContainSingle();

        await repo.UpdateAsync(log);
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task QuarantinedPunchRepository_CoversAllMethods()
    {
        await using var ctx = CreateContext();
        var repo = new QuarantinedPunchRepository(ctx);
        var devId = DeviceId.From("D1");
        var t = new DateTime(2020, 1, 1, 8, 0, 0);
        var q = QuarantinedPunch.Create("100", devId, t, "America/Mexico_City", 1, 0, "SDK", "too old");

        await repo.AddRangeAsync(new[] { q });
        await ctx.SaveChangesAsync();

        (await repo.GetByIdAsync(q.Id)).Should().NotBeNull();
        (await repo.GetAsync(QuarantineStatus.Pending, 10)).Should().ContainSingle();
        (await repo.GetAsync(null, 10)).Should().ContainSingle();
        (await repo.GetPendingByDeviceAsync(devId)).Should().ContainSingle();
        (await repo.GetPendingByDeviceAsync(devId, Array.Empty<Guid>())).Should().BeEmpty();
        (await repo.GetPendingByDeviceAsync(devId, new[] { q.Id })).Should().ContainSingle();
        (await repo.CountAsync(QuarantineStatus.Pending)).Should().Be(1);
        (await repo.CountAsync(null)).Should().Be(1);
        (await repo.GetExistingAsync(devId, Array.Empty<(string, DateTime)>())).Should().BeEmpty();
        (await repo.GetExistingAsync(devId, new[] { ("100", t) })).Should().ContainSingle();
    }

    [Fact]
    public async Task PunchAssignmentRepository_CoversAllMethods()
    {
        await using var ctx = CreateContext();
        var repo = new PunchAssignmentRepository(ctx);
        var recId = AttendanceRecordId.From(Guid.NewGuid());
        var empId = EmployeeId.From("100");
        var wd = new DateOnly(2026, 10, 5);
        var pa = PunchAssignment.Create(recId, empId, wd, PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic);

        repo.Add(pa);
        await ctx.SaveChangesAsync();

        (await repo.GetByRecordIdsAsync(Array.Empty<AttendanceRecordId>())).Should().BeEmpty();
        (await repo.GetByRecordIdsAsync(new[] { recId })).Should().ContainSingle();
        (await repo.GetByEmployeeAndWorkDateRangeAsync(empId, wd.AddDays(-1), wd.AddDays(1))).Should().ContainSingle();
        (await repo.GetByRecordIdAsync(recId)).Should().NotBeNull();

        repo.Update(pa); // tracked -> early return
        ctx.Entry(pa).State = EntityState.Detached;
        repo.Update(pa); // detached -> attaches
        await ctx.SaveChangesAsync();

        repo.Remove(pa);
        await ctx.SaveChangesAsync();
        (await repo.GetByRecordIdAsync(recId)).Should().BeNull();
    }

    [Fact]
    public async Task CatalogRepositoriesAndQueries_CoverBranchDepartmentPositionAndShift()
    {
        await using var ctx = CreateContext();

        var branchRepo = new BranchRepository(ctx);
        var deptRepo = new DepartmentRepository(ctx);
        var posRepo = new PositionRepository(ctx);

        var branch = Branch.Create("A01", "Matriz", "Dir");
        var pos = Position.Create("Analista", "Desc", 12000m, false);
        var dept = Department.Create("TI", "Sistemas");
        dept.AddPosition(pos);

        await branchRepo.AddAsync(branch);
        await posRepo.AddAsync(pos);
        await deptRepo.AddAsync(dept);

        var dayShift = Shift.Create("Dia", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var mixedShift = Shift.Create("Mixto", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Mixto,
            new[]
            {
                ShiftDay.ForShift(DayOfWeek.Monday, dayShift),
                new ShiftDay(DayOfWeek.Tuesday, TimeSpan.FromHours(9), TimeSpan.FromHours(8), ShiftType.Matutino)
            });
        ctx.Shifts.AddRange(dayShift, mixedShift);
        await ctx.SaveChangesAsync();

        (await branchRepo.GetAllAsync()).Should().ContainSingle();
        (await branchRepo.GetByIdAsync(branch.Id)).Should().NotBeNull();
        branchRepo.Update(branch);
        branchRepo.Delete(branch);

        (await posRepo.GetAllAsync()).Should().ContainSingle();
        (await posRepo.GetByIdAsync(pos.Id)).Should().NotBeNull();
        posRepo.Update(pos);
        posRepo.Delete(pos);

        (await deptRepo.GetAllAsync()).Should().ContainSingle();
        (await deptRepo.GetByIdAsync(dept.Id)).Should().NotBeNull();

        var deptQueries = new DepartmentQueries(ctx);
        (await deptQueries.GetAllDepartmentsAsync()).Should().ContainSingle();
        (await deptQueries.GetDepartmentByIdAsync(dept.Id.Value)).Should().NotBeNull();
        (await deptQueries.GetDepartmentByIdAsync(Guid.NewGuid())).Should().BeNull();

        var shiftQueries = new ShiftQueries(ctx);
        (await shiftQueries.GetAllShiftsAsync()).Should().HaveCount(2);

        deptRepo.Update(dept);
        deptRepo.Delete(dept);
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task AttendanceConsolidationRepository_InMemoryQueriesAndEmptyGuards()
    {
        await using var ctx = CreateContext();
        var repo = new AttendanceConsolidationRepository(ctx);
        var empId = EmployeeId.From("100");
        var day = new DateTime(2026, 10, 5);

        await repo.RequestRangesAsync(Array.Empty<(EmployeeId, DateTime, DateTime)>());
        (await repo.CompleteManyAsync(Array.Empty<(Guid, int)>(), "c1")).Should().BeEmpty();
        (await repo.GetActiveByEmployeeAsync(empId)).Should().BeNull();
        (await repo.CountUnfinishedInRangeAsync(day, day.AddDays(1))).Should().Be(0);

        var health = await repo.GetHealthAsync();
        health.Pending.Should().Be(0);
        health.Failed.Should().Be(0);
        health.OldestPendingRequestedAt.Should().BeNull();
    }

    [Fact]
    public async Task SystemAlertAndConfigurationRepositories_CoverAllMethods()
    {
        await using var ctx = CreateContext();
        var alertRepo = new SystemAlertRepository(ctx);
        var alert = SystemAlert.Create(AlertType.DeviceOffline, "D1", "Offline");
        await alertRepo.AddAsync(alert);
        await ctx.SaveChangesAsync();

        (await alertRepo.ExistsAsync(AlertType.DeviceOffline, "D1")).Should().BeTrue();
        (await alertRepo.GetActiveAlertsAsync()).Should().ContainSingle();

        var cfgRepo = new SystemConfigurationRepository(ctx);
        var cfg = SystemConfiguration.CreateDefault();
        cfgRepo.Add(cfg);
        await ctx.SaveChangesAsync();

        (await cfgRepo.GetConfigurationAsync()).Should().NotBeNull();
        cfgRepo.Update(cfg);
        await ctx.SaveChangesAsync();
    }
}
