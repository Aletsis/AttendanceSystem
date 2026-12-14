using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Employees;

public class EmployeeQueriesTests
{
    private static (Employee Emp1, Employee Emp2, Branch Branch, Department Dept, Position Pos, Shift Shift) BuildSampleData()
    {
        var branch = Branch.Create("S01", "Sucursal Norte", "Calle 1");
        var dept = Department.Create("Operaciones", "Ops");
        var pos = Position.Create("Operador", "Op", 10000m);
        var shift = Shift.Create("Matutino", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Matutino);

        var emp1 = Employee.Create(
            EmployeeId.From("10"), "Ana", "Gomez", "ana@test.com", "555-1234",
            new DateTime(2024, 1, 15), Gender.Female, branch.Id, dept.Id, pos.Id,
            ShiftType.Matutino, shift.Id,
            restDays: new[] { WeekDay.Domingo, WeekDay.Lunes, WeekDay.Martes, WeekDay.Miercoles, WeekDay.Jueves, WeekDay.Viernes, WeekDay.Sabado },
            overtimeAuthorized: true, cardNumber: "CARD1", devicePassword: "123");

        var emp2 = Employee.Create(
            EmployeeId.From("2"), "Luis", "Perez", null, null,
            new DateTime(2024, 2, 1), Gender.Male, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(),
            ShiftType.Rotativo, null);

        return (emp1, emp2, branch, dept, pos, shift);
    }

    [Fact]
    public async Task GetEmployeesWithPagination_MapsAllFieldsAndHandlesErrors()
    {
        var (emp1, emp2, branch, dept, pos, shift) = BuildSampleData();
        var empRepo = new Mock<IEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var deptRepo = new Mock<IDepartmentRepository>();
        var posRepo = new Mock<IPositionRepository>();
        var shiftRepo = new Mock<IShiftRepository>();

        empRepo.Setup(r => r.GetPaginatedAsync(
                1, 10, "a", "Id", 1, null, null, null, null, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new[] { emp1, emp2 }, 2));
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { branch });
        deptRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { dept });
        posRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { pos });
        shiftRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { shift });

        var handler = new GetEmployeesWithPaginationQueryHandler(
            empRepo.Object, branchRepo.Object, deptRepo.Object, posRepo.Object, shiftRepo.Object,
            NullLogger<GetEmployeesWithPaginationQueryHandler>.Instance);

        var res = await handler.Handle(new GetEmployeesWithPaginationQuery(1, 10, "a", "Id", 1), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.TotalCount.Should().Be(2);
        res.Value.Items.Should().HaveCount(2);
        res.Value.Items[0].BranchName.Should().Be("Sucursal Norte");
        res.Value.Items[0].DepartmentName.Should().Be("Operaciones");
        res.Value.Items[0].PositionName.Should().Be("Operador");
        res.Value.Items[0].ScheduleName.Should().Be("Matutino");
        res.Value.Items[0].RestDayName.Should().Contain("Domingo").And.Contain("Sábado").And.Contain("Miércoles");
        res.Value.Items[1].BranchName.Should().Be("N/A");
        res.Value.Items[1].ScheduleName.Should().BeNull();

        empRepo.Setup(r => r.GetPaginatedAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(),
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<IEnumerable<string>?>(),
                It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(), It.IsAny<IEnumerable<string>?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        var fail = await handler.Handle(new GetEmployeesWithPaginationQuery(1, 10, null, null, null), CancellationToken.None);
        fail.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task GetEmployeeById_FoundNotFoundAndErrorPaths()
    {
        var (emp1, emp2, branch, dept, pos, shift) = BuildSampleData();
        var empRepo = new Mock<IEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var deptRepo = new Mock<IDepartmentRepository>();
        var posRepo = new Mock<IPositionRepository>();
        var shiftRepo = new Mock<IShiftRepository>();

        var handler = new GetEmployeeByIdQueryHandler(
            empRepo.Object, branchRepo.Object, deptRepo.Object, posRepo.Object, shiftRepo.Object,
            NullLogger<GetEmployeeByIdQueryHandler>.Instance);

        // Not found
        empRepo.Setup(r => r.GetByIdAsync(EmployeeId.From("999"), It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        (await handler.Handle(new GetEmployeeByIdQuery("999"), CancellationToken.None)).IsFailure.Should().BeTrue();

        // Found with all related entities
        empRepo.Setup(r => r.GetByIdAsync(emp1.Id, It.IsAny<CancellationToken>())).ReturnsAsync(emp1);
        branchRepo.Setup(r => r.GetByIdAsync(emp1.BranchId, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        deptRepo.Setup(r => r.GetByIdAsync(emp1.DepartmentId, It.IsAny<CancellationToken>())).ReturnsAsync(dept);
        posRepo.Setup(r => r.GetByIdAsync(emp1.PositionId, It.IsAny<CancellationToken>())).ReturnsAsync(pos);
        shiftRepo.Setup(r => r.GetByIdAsync(emp1.ScheduleId!, It.IsAny<CancellationToken>())).ReturnsAsync(shift);

        var ok1 = await handler.Handle(new GetEmployeeByIdQuery("10"), CancellationToken.None);
        ok1.IsSuccess.Should().BeTrue();
        ok1.Value.FullName.Should().Be("Ana Gomez");
        ok1.Value.BranchName.Should().Be("Sucursal Norte");
        ok1.Value.ScheduleName.Should().Be("Matutino");
        ok1.Value.RestDayName.Should().Contain("Lunes").And.Contain("Viernes");

        // Found with missing related entities & no schedule
        empRepo.Setup(r => r.GetByIdAsync(emp2.Id, It.IsAny<CancellationToken>())).ReturnsAsync(emp2);
        var ok2 = await handler.Handle(new GetEmployeeByIdQuery("2"), CancellationToken.None);
        ok2.IsSuccess.Should().BeTrue();
        ok2.Value.BranchName.Should().Be("N/A");
        ok2.Value.ScheduleName.Should().BeNull();

        // Exception
        empRepo.Setup(r => r.GetByIdAsync(EmployeeId.From("ERR"), It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
        (await handler.Handle(new GetEmployeeByIdQuery("ERR"), CancellationToken.None)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task GetAllEmployees_OrdersByLengthThenIdAndHandlesErrors()
    {
        var (emp1, emp2, branch, dept, pos, shift) = BuildSampleData();
        var empRepo = new Mock<IEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var deptRepo = new Mock<IDepartmentRepository>();
        var posRepo = new Mock<IPositionRepository>();
        var shiftRepo = new Mock<IShiftRepository>();

        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp1, emp2 });
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { branch });
        deptRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { dept });
        posRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { pos });
        shiftRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { shift });

        var handler = new GetAllEmployeesQueryHandler(
            empRepo.Object, branchRepo.Object, deptRepo.Object, posRepo.Object, shiftRepo.Object,
            NullLogger<GetAllEmployeesQueryHandler>.Instance);

        var res = await handler.Handle(new GetAllEmployeesQuery(), CancellationToken.None);
        res.IsSuccess.Should().BeTrue();
        res.Value.Should().HaveCount(2);
        // "2" (length 1) comes before "10" (length 2)
        res.Value[0].Id.Should().Be("2");
        res.Value[1].Id.Should().Be("10");
        res.Value[1].RestDayName.Should().Contain("Martes").And.Contain("Jueves");

        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("fail"));
        (await handler.Handle(new GetAllEmployeesQuery(), CancellationToken.None)).IsFailure.Should().BeTrue();
    }
}
