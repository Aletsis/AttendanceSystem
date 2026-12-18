using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Xunit;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class EmployeeEffectiveScheduleTests
{
    private static Employee CreateEmployee(BranchId branchId, ShiftId shiftId, DateTime hireDate) =>
        Employee.Create(
            EmployeeId.From("500"),
            "Ana",
            "Lopez",
            "ana@empresa.com",
            "5512345678",
            hireDate,
            Gender.Female,
            branchId,
            DepartmentId.CreateNew(),
            PositionId.CreateNew(),
            ShiftType.Matutino,
            shiftId,
            WeekDay.Domingo);

    [Fact]
    public void Update_WithFutureEffectiveFrom_DoesNotOverwriteCurrentScheduleOrPullForwardOnLaterEdit()
    {
        var branchId = BranchId.CreateNew();
        var shift1 = ShiftId.CreateNew();
        var shift2 = ShiftId.CreateNew();
        var hireDate = DateTime.Today.AddDays(-30);
        var futureDate = DateTime.Today.AddDays(10);
        var emp = CreateEmployee(branchId, shift1, hireDate);

        // 1. Programar cambio de horario para una fecha futura
        var recalc1 = emp.Update(
            emp.FirstName, emp.LastName, emp.Email, emp.PhoneNumber, emp.HireDate, emp.Gender, emp.Status,
            branchId, emp.DepartmentId, emp.PositionId, ShiftType.Vespertino, shift2, WeekDay.Sabado,
            false, OvertimeCalculationMethod.NoRounding, OvertimeCapType.None, null, false,
            null, null, null, 0, new[] { WeekDay.Sabado }, effectiveFrom: futureDate);

        recalc1.Should().Be(futureDate);
        emp.ScheduleId.Should().Be(shift1, "hoy sigue vigente el horario original");
        emp.ShiftType.Should().Be(ShiftType.Matutino);
        emp.GetEffectiveRestDays().Should().Equal(WeekDay.Domingo);
        emp.AssignmentOn(DateTime.Today).ScheduleId.Should().Be(shift1);
        emp.AssignmentOn(futureDate).ScheduleId.Should().Be(shift2);

        // 2. Editar un dato no relacionado hoy (teléfono) pasando los valores vigentes actuales
        var recalc2 = emp.Update(
            emp.FirstName, emp.LastName, emp.Email, "5599999999", emp.HireDate, emp.Gender, emp.Status,
            emp.BranchId, emp.DepartmentId, emp.PositionId, emp.ShiftType, emp.ScheduleId, emp.RestDay,
            false, OvertimeCalculationMethod.NoRounding, OvertimeCapType.None, null, false,
            null, null, null, 0, emp.GetEffectiveRestDays(), effectiveFrom: null);

        recalc2.Should().BeNull("editar solo el teléfono no debe adelantar el cambio futuro ni recalcular");
        emp.AssignmentOn(DateTime.Today).ScheduleId.Should().Be(shift1);
        emp.AssignmentOn(futureDate).ScheduleId.Should().Be(shift2);
    }

    [Fact]
    public void Update_WithPastEffectiveFrom_UpdatesCurrentScheduleAndReturnsEffectiveDate()
    {
        var branchId = BranchId.CreateNew();
        var shift1 = ShiftId.CreateNew();
        var shift2 = ShiftId.CreateNew();
        var hireDate = DateTime.Today.AddDays(-30);
        var effectiveFrom = DateTime.Today.AddDays(-5);
        var emp = CreateEmployee(branchId, shift1, hireDate);

        var recalc = emp.Update(
            emp.FirstName, emp.LastName, emp.Email, emp.PhoneNumber, emp.HireDate, emp.Gender, emp.Status,
            branchId, emp.DepartmentId, emp.PositionId, ShiftType.Vespertino, shift2, WeekDay.Domingo,
            false, OvertimeCalculationMethod.NoRounding, OvertimeCapType.None, null, false,
            null, null, null, 0, new[] { WeekDay.Domingo }, effectiveFrom: effectiveFrom);

        recalc.Should().Be(effectiveFrom);
        emp.ScheduleId.Should().Be(shift2);
        emp.AssignmentOn(effectiveFrom.AddDays(-1)).ScheduleId.Should().Be(shift1);
        emp.AssignmentOn(effectiveFrom).ScheduleId.Should().Be(shift2);
    }
}
