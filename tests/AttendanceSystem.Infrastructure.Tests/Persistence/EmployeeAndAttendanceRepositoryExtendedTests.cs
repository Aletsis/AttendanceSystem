using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class EmployeeAndAttendanceRepositoryExtendedTests
{
    private static AttendanceDbContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"EmpAttRepo_{Guid.NewGuid()}")
            .Options;
        return new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
    }

    [Fact]
    public async Task EmployeeRepository_GetPaginated_FiltersByCatalogsStatusTextAndSorts()
    {
        await using var ctx = CreateContext();
        var branch = Branch.Create("M01", "Matriz", "Calle 1");
        var dept = Department.Create("Ventas", "Desc");
        var pos = Position.Create("Vendedor", "Desc", 15000m, false);
        var shiftId = ShiftId.From(Guid.NewGuid());

        ctx.Branches.Add(branch);
        ctx.Departments.Add(dept);
        ctx.Positions.Add(pos);

        var e1 = Employee.Create(EmployeeId.From("2"), "Ana", "Gómez", "a@b.com", null, DateTime.Today, Gender.Female, branch.Id, dept.Id, pos.Id, ShiftType.Matutino, shiftId);
        var e2 = Employee.Create(EmployeeId.From("10"), "Carlos", "Pérez", "c@b.com", null, DateTime.Today, Gender.Male, branch.Id, dept.Id, pos.Id, ShiftType.Matutino, shiftId);
        ctx.Employees.AddRange(e1, e2);
        await ctx.SaveChangesAsync();

        var repo = new EmployeeRepository(ctx);

        (await repo.IsShiftInUseAsync(shiftId)).Should().BeTrue();
        (await repo.IsDepartmentInUseAsync(dept.Id)).Should().BeTrue();
        (await repo.IsPositionInUseAsync(pos.Id)).Should().BeTrue();
        (await repo.GetByBranchAsync(branch.Id)).Should().HaveCount(2);
        (await repo.GetByDepartmentAsync(dept.Id)).Should().HaveCount(2);

        // Natural ID sort asc ("2" before "10")
        var (itemsAsc, totalAsc) = await repo.GetPaginatedAsync(0, 10, null, "ID", 1,
            branchFilter: new[] { "Matriz" },
            departmentFilter: new[] { "Ventas" },
            positionFilter: new[] { "Vendedor" },
            statusFilter: new[] { "Alta" });
        totalAsc.Should().Be(2);
        itemsAsc.Select(e => e.Id.Value).Should().Equal("2", "10");

        // Natural ID sort desc
        var (itemsDesc, _) = await repo.GetPaginatedAsync(0, 10, null, "ID", 2);
        itemsDesc.Select(e => e.Id.Value).Should().Equal("10", "2");

        // Sort by Nombre Completo asc/desc and Estado asc/desc
        (await repo.GetPaginatedAsync(0, 10, null, "Nombre Completo", 1)).Items.First().FirstName.Should().Be("Ana");
        (await repo.GetPaginatedAsync(0, 10, null, "Nombre Completo", 2)).Items.First().FirstName.Should().Be("Carlos");
        (await repo.GetPaginatedAsync(0, 10, null, "Estado", 1)).TotalCount.Should().Be(2);
        (await repo.GetPaginatedAsync(0, 10, null, "Estado", 2)).TotalCount.Should().Be(2);

        // Text search accent-insensitive + idFilter + nameFilter + empty match
        (await repo.GetPaginatedAsync(0, 10, "gomez", null, null)).Items.Should().ContainSingle(e => e.Id.Value == "2");
        (await repo.GetPaginatedAsync(0, 10, null, null, null, idFilter: "10", nameFilter: "perez")).Items.Should().ContainSingle(e => e.Id.Value == "10");
        (await repo.GetPaginatedAsync(0, 10, "no_match_xyz", null, null)).TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task AttendanceRepository_CoversRemainingQueriesAndUpdateDetach()
    {
        await using var ctx = CreateContext();
        var repo = new AttendanceRepository(ctx);
        var empId = EmployeeId.From("100");
        var devId = DeviceId.From("D1");
        var dlId = DownloadLogId.From(Guid.NewGuid());
        var t1 = new DateTime(2026, 10, 5, 14, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 10, 5, 22, 0, 0, DateTimeKind.Utc);

        var r1 = AttendanceRecord.Create(empId, devId, t1, VerifyMethod.Fingerprint, CheckType.CheckIn, workDate: new DateOnly(2026, 10, 5));
        var r2 = AttendanceRecord.Create(empId, devId, t2, VerifyMethod.Fingerprint, CheckType.CheckOut, workDate: new DateOnly(2026, 10, 5));
        await repo.AddRangeAsync(new[] { r1, r2 });
        await ctx.SaveChangesAsync();

        (await repo.GetByIdentitiesAsync(Array.Empty<(EmployeeId, DateTime)>())).Should().BeEmpty();
        (await repo.GetByIdentitiesAsync(new[] { (empId, t1) })).Should().ContainSingle();
        (await repo.GetLatestByDeviceAsync(devId))!.Id.Should().Be(r2.Id);
        (await repo.GetReceivedAfterAsync(DateTime.UtcNow.AddHours(-1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 10))).Should().HaveCount(2);
        (await repo.GetPunchDaySummaryAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 10))).Should().ContainSingle(s => s.Count == 2);
        (await repo.GetByDeviceAndDateRangeAsync(devId, t1.AddHours(-1), t2.AddHours(1))).Should().HaveCount(2);
        (await repo.GetByDownloadLogIdAsync(dlId)).Should().BeEmpty();
        (await repo.HasPunchForDateAsync(empId, new DateTime(2026, 10, 5))).Should().BeTrue();
        (await repo.GetAllAsync()).Should().HaveCount(2);

        repo.Detach(r1);
        await repo.UpdateAsync(r1);
        await ctx.SaveChangesAsync();
    }
}
