using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Roster.Commands.GenerateRotationPattern;
using AttendanceSystem.Application.Features.Roster.Queries.GetShiftRoster;
using AttendanceSystem.Application.Features.Shifts.Commands.UpdateShift;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Roster;

public class RosterAndShiftHandlersTests
{
    [Fact]
    public async Task UpdateShift_CoversNotFoundUsedByMixedSuccessPaidLunchAndException()
    {
        var repo = new Mock<IShiftRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new UpdateShiftCommandHandler(repo.Object, uow.Object);

        var shift = Shift.Create("Matutino", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Matutino);

        // 1. Not found
        repo.Setup(r => r.GetByIdAsync(shift.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Shift?)null);
        (await handler.Handle(new UpdateShiftCommand(shift.Id.Value, "M2", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Matutino), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        // 2. Converting shift used by a Mixto shift -> rejected
        repo.Setup(r => r.GetByIdAsync(shift.Id, It.IsAny<CancellationToken>())).ReturnsAsync(shift);
        var mixed = Shift.Create("Mixto Semana", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Mixto,
            new[] { ShiftDay.ForShift(DayOfWeek.Monday, shift) });
        repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { shift, mixed });

        var usedErr = await handler.Handle(new UpdateShiftCommand(shift.Id.Value, "Ahora Rotativo", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Rotativo), CancellationToken.None);
        usedErr.IsFailure.Should().BeTrue();
        usedErr.Error.Should().Contain("Mixto Semana");

        // 3. Valid update with UpdatePaidLunchMinutes
        var ok = await handler.Handle(new UpdateShiftCommand(
            shift.Id.Value, "Matutino Mod", TimeSpan.FromHours(7), 15, TimeSpan.FromHours(8), ShiftType.Matutino,
            PaidLunchMinutes: 30, UpdatePaidLunchMinutes: true), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        shift.Name.Should().Be("Matutino Mod");
        shift.PaidLunchMinutes.Should().Be(30);
        repo.Verify(r => r.Update(shift), Times.Once);
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // 4. Exception path
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("save err"));
        var exRes = await handler.Handle(new UpdateShiftCommand(shift.Id.Value, "Matutino Mod", TimeSpan.FromHours(7), 15, TimeSpan.FromHours(8), ShiftType.Matutino), CancellationToken.None);
        exRes.IsFailure.Should().BeTrue();
        exRes.Error.Should().Contain("save err");
    }

    [Fact]
    public void RotationSchemeModel_InitializeValidateAndToCommand_AllBranches()
    {
        var model = new RotationSchemeModel();

        // Empty / null InitializeShifts does nothing
        model.InitializeShifts(Array.Empty<ShiftDto>());
        model.Shift1.Should().Be(Guid.Empty);

        var s1 = new ShiftDto(Guid.NewGuid(), "S1", TimeSpan.FromHours(6), TimeSpan.FromHours(14), 10, TimeSpan.FromHours(8), ShiftType.Matutino, Array.Empty<ShiftDayDto>(), false, 0);
        var s2 = new ShiftDto(Guid.NewGuid(), "S2", TimeSpan.FromHours(14), TimeSpan.FromHours(22), 10, TimeSpan.FromHours(8), ShiftType.Vespertino, Array.Empty<ShiftDayDto>(), false, 0);
        var s3 = new ShiftDto(Guid.NewGuid(), "S3", TimeSpan.FromHours(22), TimeSpan.FromHours(6), 10, TimeSpan.FromHours(8), ShiftType.Nocturno, Array.Empty<ShiftDayDto>(), false, 0);

        // 1 shift fallback
        var singleModel = new RotationSchemeModel();
        singleModel.InitializeShifts(new[] { s1 });
        singleModel.Shift1.Should().Be(s1.Id);
        singleModel.Shift2.Should().Be(s1.Id);
        singleModel.Shift3.Should().Be(s1.Id);
        singleModel.BaseShift.Should().Be(s1.Id);

        // 3 shifts
        model.InitializeShifts(new[] { s1, s2, s3 });
        model.Shift1.Should().Be(s1.Id);
        model.Shift2.Should().Be(s2.Id);
        model.Shift3.Should().Be(s3.Id);
        model.PrimaryShift.Should().Be(s1.Id);
        model.ProfileRestDays.Should().Contain(DayOfWeek.Sunday);

        // Validation failures
        var mInvalid = new RotationSchemeModel { StartDate = null };
        mInvalid.Validate().IsValid.Should().BeFalse();

        mInvalid = new RotationSchemeModel { IsIndefinite = false, EndDate = null };
        mInvalid.Validate().IsValid.Should().BeFalse();

        mInvalid = new RotationSchemeModel { SchemeType = RotationSchemeType.Rotativo3x8, RestDayMode = RotationRestDayMode.FixedDaysOfWeek, SelectedFixedRestDays = Array.Empty<DayOfWeek>() };
        mInvalid.Validate().IsValid.Should().BeFalse();

        mInvalid = new RotationSchemeModel { SchemeType = RotationSchemeType.Rotativo3x8, Shift1 = Guid.Empty };
        mInvalid.Validate().IsValid.Should().BeFalse();

        mInvalid = new RotationSchemeModel { SchemeType = RotationSchemeType.Rotativo2x8, Shift1 = s1.Id, Shift2 = Guid.Empty };
        mInvalid.Validate().IsValid.Should().BeFalse();

        mInvalid = new RotationSchemeModel { SchemeType = RotationSchemeType.Esquema24x48, BaseShift = Guid.Empty };
        mInvalid.Validate().IsValid.Should().BeFalse();

        // Valid 3x8 + ToCommand (indefinite)
        model.Validate().IsValid.Should().BeTrue();
        var cmd3 = model.ToCommand(new List<string> { "E1" });
        cmd3.ShiftIds.Should().HaveCount(3);
        cmd3.EndDate.Should().Be(model.StartDate!.Value.AddMonths(model.IndefiniteHorizonMonths));

        // Valid 2x8 + ToCommand (non-indefinite)
        model.SchemeType = RotationSchemeType.Rotativo2x8;
        model.IsIndefinite = false;
        model.EndDate = model.StartDate!.Value.AddDays(60);
        model.Validate().IsValid.Should().BeTrue();
        var cmd2 = model.ToCommand(new List<string> { "E1" });
        cmd2.ShiftIds.Should().HaveCount(2);
        cmd2.EndDate.Should().Be(model.EndDate);

        // Valid Esquema24x48 + PrimaryShift + ProfileRestDays null + ToCommand
        model.SchemeType = RotationSchemeType.Esquema24x48;
        model.PrimaryShift.Should().Be(model.BaseShift);
        model.ProfileRestDays.Should().BeNull();
        model.Validate().IsValid.Should().BeTrue();
        var cmdBase = model.ToCommand(new List<string> { "E1" });
        cmdBase.ShiftIds.Should().ContainSingle().Which.Should().Be(model.BaseShift);
    }

    [Fact]
    public async Task GetShiftRoster_MapsShiftsRestDaysAndUnknownEmployees()
    {
        var rosterRepo = new Mock<IShiftRosterRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var shiftRepo = new Mock<IShiftRepository>();

        var branchId = BranchId.CreateNew();
        var shift = Shift.Create("Matutino", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var emp = Employee.Create(EmployeeId.From("E1"), "Ana", "Lopez", "a@t.com", null,
            new DateTime(2024, 1, 1), Gender.Female, branchId, DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Rotativo, null);

        var r1 = ShiftRoster.Create(emp.Id, new DateTime(2026, 7, 2), shift.Id, false, "Turno normal");
        var r2 = ShiftRoster.Create(EmployeeId.From("E-UNKNOWN"), new DateTime(2026, 7, 1), null, true, "Descanso");

        rosterRepo.Setup(r => r.GetByDateRangeAsync(
                new DateTime(2026, 7, 1), new DateTime(2026, 7, 7), branchId, emp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ShiftRoster> { r1, r2 });
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp });
        shiftRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { shift });

        var handler = new GetShiftRosterQueryHandler(rosterRepo.Object, empRepo.Object, shiftRepo.Object);
        var res = await handler.Handle(new GetShiftRosterQuery(new DateTime(2026, 7, 1), new DateTime(2026, 7, 7), branchId.Value, "E1"), CancellationToken.None);

        res.Should().HaveCount(2);
        // Ordered by Date ascending
        res[0].EmployeeName.Should().Be("E-UNKNOWN");
        res[0].IsRestDay.Should().BeTrue();
        res[0].ShiftName.Should().Be("Día de Descanso");

        res[1].EmployeeName.Should().Be("Ana Lopez");
        res[1].ShiftName.Should().Be("Matutino");
        res[1].IsRestDay.Should().BeFalse();
    }
}
