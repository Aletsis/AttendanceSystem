using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class EmployeeLifecycleTests
{
    private static Employee CreateBaseEmployee(DateTime? hireDate = null, BranchId? branchId = null) =>
        Employee.Create(
            EmployeeId.From("EMP-50"),
            "Carlos",
            "Ruiz",
            "carlos@empresa.com",
            "5551234567",
            hireDate ?? new DateTime(2025, 1, 1),
            Gender.Male,
            branchId ?? BranchId.CreateNew(),
            DepartmentId.CreateNew(),
            PositionId.CreateNew(),
            ShiftType.Matutino,
            ShiftId.CreateNew(),
            restDay: WeekDay.Domingo);

    [Fact]
    public void UpdateBiometrics_AuditMethods_AndValidation_ShouldWork()
    {
        var emp = CreateBaseEmployee();
        var fp1 = new EmployeeFingerprint(1, "T1");
        var fp1Updated = new EmployeeFingerprint(1, "T1-NEW");
        var fp2 = new EmployeeFingerprint(2, "T2");

        emp.UpdateBiometrics("CARD-1", "1234", "FACE-1", new List<EmployeeFingerprint> { fp1, fp2 }, "photo.jpg");
        emp.CardNumber.Should().Be("CARD-1");
        emp.DevicePassword.Should().Be("1234");
        emp.FaceTemplate.Should().Be("FACE-1");
        emp.Photo.Should().Be("photo.jpg");
        emp.Fingerprints.Should().HaveCount(2);

        // Replacing same finger index
        emp.UpdateBiometrics(fingerprints: new List<EmployeeFingerprint> { fp1Updated });
        emp.Fingerprints.Should().HaveCount(2);
        emp.Fingerprints.Single(f => f.FingerIndex == 1).Template.Should().Be("T1-NEW");

        emp.UpdateDevicePrivilege(DevicePrivilege.Admin);
        emp.DevicePrivilege.Should().Be(DevicePrivilege.Admin);

        var createdAt = new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var updatedAt = new DateTime(2025, 2, 1, 10, 0, 0, DateTimeKind.Utc);
        emp.SetCreatedAudit(createdAt, "creator");
        emp.SetUpdatedAudit(updatedAt, "editor");
        emp.CreatedAt.Should().Be(createdAt);
        emp.CreatedBy.Should().Be("creator");
        emp.UpdatedAt.Should().Be(updatedAt);
        emp.UpdatedBy.Should().Be("editor");

        emp.SetStatus(EmployeeStatus.Vacaciones);
        emp.Status.Should().Be(EmployeeStatus.Vacaciones);

        // Name / Email length validations
        var longName = new string('A', 101);
        var longEmail = new string('a', 250) + "@test.com";
        ((Action)(() => Employee.Create(EmployeeId.From("E"), longName, "Last", null, null, DateTime.Today,
            Gender.Male, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Matutino)))
            .Should().Throw<DomainException>();
        ((Action)(() => Employee.Create(EmployeeId.From("E"), "First", "Last", longEmail, null, DateTime.Today,
            Gender.Male, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Matutino)))
            .Should().Throw<DomainException>();
    }

    [Fact]
    public void LeavePeriods_StartOverlapSplitTrimEndAndRefresh_ShouldWork()
    {
        var emp = CreateBaseEmployee(new DateTime(2025, 1, 1));

        // Invalid status / dates / before hire
        ((Action)(() => emp.StartLeave(EmployeeStatus.Alta, new DateTime(2025, 6, 1), new DateTime(2025, 6, 5))))
            .Should().Throw<DomainException>();
        ((Action)(() => emp.StartLeave(EmployeeStatus.Vacaciones, new DateTime(2025, 6, 10), new DateTime(2025, 6, 5))))
            .Should().Throw<DomainException>();
        ((Action)(() => emp.StartLeave(EmployeeStatus.Vacaciones, new DateTime(2024, 12, 1), new DateTime(2024, 12, 5))))
            .Should().Throw<DomainException>();

        // 1. Add vacation June 1 - June 20
        emp.StartLeave(EmployeeStatus.Vacaciones, new DateTime(2025, 6, 1), new DateTime(2025, 6, 20));
        emp.StatusPeriods.Should().HaveCount(1);
        emp.StatusOn(new DateTime(2025, 6, 10)).Should().Be(EmployeeStatus.Vacaciones);
        emp.IsActiveOn(new DateTime(2025, 6, 10)).Should().BeFalse();
        emp.IsActiveDuring(new DateTime(2025, 6, 1), new DateTime(2025, 6, 20)).Should().BeFalse();
        emp.IsActiveDuring(new DateTime(2025, 6, 1), new DateTime(2025, 6, 25)).Should().BeTrue();

        // 2. Overlap in the middle (splits existing into head + tail): June 5 - June 10 Incapacidad
        emp.StartLeave(EmployeeStatus.Incapacidad, new DateTime(2025, 6, 5), new DateTime(2025, 6, 10));
        emp.StatusPeriods.Should().HaveCount(3);
        emp.StatusOn(new DateTime(2025, 6, 7)).Should().Be(EmployeeStatus.Incapacidad);
        emp.StatusOn(new DateTime(2025, 6, 15)).Should().Be(EmployeeStatus.Vacaciones);

        // 3. Overlap trimming start of tail: June 10 - June 12 BajaTemporal
        emp.StartLeave(EmployeeStatus.BajaTemporal, new DateTime(2025, 6, 10), new DateTime(2025, 6, 12));
        emp.StatusOn(new DateTime(2025, 6, 11)).Should().Be(EmployeeStatus.BajaTemporal);

        // 4. Overlap covering entire sub-period removes it and closes head: June 3 - June 30
        emp.StartLeave(EmployeeStatus.Vacaciones, new DateTime(2025, 6, 3), new DateTime(2025, 6, 30));
        emp.StatusOn(new DateTime(2025, 6, 2)).Should().Be(EmployeeStatus.Vacaciones);

        // 5. EndLeave on exact start removes period; EndLeave mid-period closes day before
        emp.EndLeave(new DateTime(2025, 6, 10));
        emp.IsActiveOn(new DateTime(2025, 6, 10)).Should().BeTrue();
        emp.IsActiveOn(new DateTime(2025, 6, 9)).Should().BeFalse();

        emp.EndLeave(new DateTime(2025, 6, 1)); // removes [June 1..June 2]
        emp.IsActiveOn(new DateTime(2025, 6, 1)).Should().BeTrue();

        // EndLeave when not on leave throws
        ((Action)(() => emp.EndLeave(new DateTime(2025, 8, 1)))).Should().Throw<DomainException>();

        // RefreshStatus returns true when transitioning
        emp.StartLeave(EmployeeStatus.Vacaciones, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(5));
        emp.Status.Should().Be(EmployeeStatus.Vacaciones);
        emp.RefreshStatus(DateTime.Today.AddDays(10)).Should().BeTrue();
        emp.Status.Should().Be(EmployeeStatus.Alta);
    }

    [Fact]
    public void Update_Terminate_Rehire_BranchHistory_AndBecomeRotating_ShouldWork()
    {
        var branch1 = BranchId.CreateNew();
        var branch2 = BranchId.CreateNew();
        var dept = DepartmentId.CreateNew();
        var pos = PositionId.CreateNew();
        var shift1 = ShiftId.CreateNew();
        var shift2 = ShiftId.CreateNew();

        var emp = CreateBaseEmployee(new DateTime(2025, 1, 1), branch1);
        emp.EmploymentPeriods.Should().HaveCount(1);
        emp.ScheduleAssignments.Should().HaveCount(1);

        // EffectiveFrom before hireDate throws
        ((Action)(() => emp.Update("Carlos", "Ruiz", null, null, new DateTime(2025, 1, 1), Gender.Male,
            EmployeeStatus.Alta, branch1, dept, pos, ShiftType.Matutino, shift1, effectiveFrom: new DateTime(2024, 12, 1))))
            .Should().Throw<DomainException>();

        // Move hire date + change branch + change overtime
        var recalc = emp.Update("Carlos", "Ruiz", "c@test.com", null, new DateTime(2024, 12, 15), Gender.Male,
            EmployeeStatus.Alta, branch2, dept, pos, ShiftType.Vespertino, shift2,
            overtimeAuthorized: true,
            overtimeCalculationMethod: OvertimeCalculationMethod.RoundByHalfHour,
            overtimeCapType: OvertimeCapType.Daily,
            overtimeCapMinutes: 120,
            calculateOvertimeBeforeEntry: true,
            effectiveFrom: new DateTime(2025, 6, 1));

        recalc.Should().Be(new DateTime(2024, 12, 15));
        emp.WasInBranchDuring(branch1, new DateTime(2025, 2, 1), new DateTime(2025, 3, 1)).Should().BeTrue();
        emp.WasInBranchDuring(branch2, new DateTime(2025, 7, 1), new DateTime(2025, 8, 1)).Should().BeTrue();
        emp.WasInBranchDuring(BranchId.CreateNew(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)).Should().BeFalse();

        // BecomeRotating
        emp.BecomeRotating(new DateTime(2025, 7, 1)).Should().BeTrue();
        emp.BecomeRotating(new DateTime(2025, 7, 1)).Should().BeFalse();
        emp.ShiftType.Should().Be(ShiftType.Rotativo);

        // Leave via Update, then return to Alta via Update
        emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Vacaciones, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: DateTime.Today.AddDays(-2), effectiveTo: DateTime.Today.AddDays(2));
        emp.Status.Should().Be(EmployeeStatus.Vacaciones);

        emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Alta, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: DateTime.Today);
        emp.Status.Should().Be(EmployeeStatus.Alta);

        // Future termination throws
        ((Action)(() => emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Baja, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: DateTime.Today.AddDays(5)))).Should().Throw<DomainException>();

        // Terminate via Update
        var termDate = DateTime.Today.AddDays(-10);
        emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Baja, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: termDate);
        emp.Status.Should().Be(EmployeeStatus.Baja);
        emp.IsEmployedOn(termDate.AddDays(1)).Should().BeFalse();
        emp.IsEmployedDuring(termDate.AddDays(1), termDate.AddDays(5)).Should().BeFalse();
        emp.IsActiveDuring(termDate.AddDays(1), termDate.AddDays(5)).Should().BeFalse();

        // Leave while Baja throws
        ((Action)(() => emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Vacaciones, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: DateTime.Today))).Should().Throw<DomainException>();

        // Rehire on or before last termination throws
        ((Action)(() => emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Alta, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: termDate))).Should().Throw<DomainException>();

        // Valid rehire via Update
        emp.Update("Carlos", "Ruiz", null, null, emp.HireDate, Gender.Male,
            EmployeeStatus.Alta, branch2, dept, pos, ShiftType.Rotativo, shift2,
            effectiveFrom: DateTime.Today.AddDays(-5));
        emp.Status.Should().Be(EmployeeStatus.Alta);
        emp.EmploymentPeriods.Should().HaveCount(2);

        // Deactivate and Activate helpers
        emp.Deactivate(DateTime.Today.AddDays(-2));
        emp.Status.Should().Be(EmployeeStatus.Baja);
        emp.Activate();
        emp.Status.Should().Be(EmployeeStatus.Alta);
    }
}
