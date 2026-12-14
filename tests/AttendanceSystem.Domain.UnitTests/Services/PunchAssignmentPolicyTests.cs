using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Services;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Services;

public class PunchAssignmentPolicyTests
{
    private static AttendanceRecord MakeRecord(EmployeeId empId, DateTime checkTimeUtc, DateOnly workDate) =>
        AttendanceRecord.Create(
            empId,
            DeviceId.From("DEV-1"),
            DateTime.SpecifyKind(checkTimeUtc, DateTimeKind.Utc),
            VerifyMethod.Fingerprint,
            CheckType.CheckIn,
            workDate: workDate,
            originalCheckTime: checkTimeUtc,
            timeZoneId: "America/Mexico_City");

    [Fact]
    public void Chronological_AndCompareChronologically_ShouldOrderByCheckTimeThenId()
    {
        var emp = EmployeeId.From("E1");
        var wd = new DateOnly(2026, 5, 10);
        var rLate = MakeRecord(emp, new DateTime(2026, 5, 10, 10, 0, 0, DateTimeKind.Utc), wd);
        var rEarly1 = MakeRecord(emp, new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc), wd);
        var rEarly2 = MakeRecord(emp, new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc), wd);

        var ordered = PunchAssignmentPolicy.Chronological(new[] { rLate, rEarly1, rEarly2 }).ToList();
        ordered[2].Should().BeSameAs(rLate);
        (ordered[0].Id.Value.CompareTo(ordered[1].Id.Value)).Should().BeNegative();

        PunchAssignmentPolicy.CompareChronologically(rEarly1, rLate).Should().BeNegative();
        PunchAssignmentPolicy.CompareChronologically(rLate, rEarly1).Should().BePositive();
        PunchAssignmentPolicy.CompareChronologically(rEarly1, rEarly2)
            .Should().Be(rEarly1.Id.Value.CompareTo(rEarly2.Id.Value));
    }

    [Fact]
    public void EnsureValid_WithValidAssignments_ShouldNotThrow()
    {
        var emp = EmployeeId.From("E1");
        var wd = new DateOnly(2026, 5, 10);
        var rIn = MakeRecord(emp, new DateTime(2026, 5, 9, 23, 50, 0, DateTimeKind.Utc), new DateOnly(2026, 5, 9));
        var rOut = MakeRecord(emp, new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc), wd);

        var proposed = new[]
        {
            PunchAssignment.Create(rIn.Id, emp, wd, PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic),
            PunchAssignment.Create(rOut.Id, emp, wd, PunchAssignmentRole.CheckOut, PunchAssignmentOrigin.Automatic)
        };
        var recordsById = new Dictionary<AttendanceRecordId, AttendanceRecord> { [rIn.Id] = rIn, [rOut.Id] = rOut };

        var act = () => PunchAssignmentPolicy.EnsureValid(emp, wd, proposed, recordsById, new Dictionary<AttendanceRecordId, DateOnly>());
        act.Should().NotThrow();
    }

    [Fact]
    public void Validate_ShouldDetectAllInvariantViolations()
    {
        var emp = EmployeeId.From("E1");
        var otherEmp = EmployeeId.From("E2");
        var wd = new DateOnly(2026, 5, 10);

        var r1 = MakeRecord(emp, new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc), wd);
        var rOtherEmp = MakeRecord(otherEmp, new DateTime(2026, 5, 10, 9, 0, 0, DateTimeKind.Utc), wd);
        var rTooOld = MakeRecord(emp, new DateTime(2026, 5, 8, 8, 0, 0, DateTimeKind.Utc), new DateOnly(2026, 5, 8));
        var rClaimed = MakeRecord(emp, new DateTime(2026, 5, 10, 17, 0, 0, DateTimeKind.Utc), wd);
        var missingId = AttendanceRecordId.CreateNew();

        var proposed = new[]
        {
            // Duplicate record in same jornada + duplicate CheckIn slot
            PunchAssignment.Create(r1.Id, emp, wd, PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic),
            PunchAssignment.Create(r1.Id, emp, wd, PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic),
            // Wrong employee/date on assignment + missing record
            PunchAssignment.Create(missingId, otherEmp, wd.AddDays(1), PunchAssignmentRole.Intermediate, PunchAssignmentOrigin.Manual),
            // Record belongs to another employee
            PunchAssignment.Create(rOtherEmp.Id, emp, wd, PunchAssignmentRole.Block1CheckOut, PunchAssignmentOrigin.Automatic),
            // Record date incompatible (2 days before workDate)
            PunchAssignment.Create(rTooOld.Id, emp, wd, PunchAssignmentRole.CheckOut, PunchAssignmentOrigin.Automatic),
            // Record already claimed by another jornada
            PunchAssignment.Create(rClaimed.Id, emp, wd, PunchAssignmentRole.Block2CheckIn, PunchAssignmentOrigin.Automatic)
        };

        var recordsById = new Dictionary<AttendanceRecordId, AttendanceRecord>
        {
            [r1.Id] = r1,
            [rOtherEmp.Id] = rOtherEmp,
            [rTooOld.Id] = rTooOld,
            [rClaimed.Id] = rClaimed
        };
        var claimedElsewhere = new Dictionary<AttendanceRecordId, DateOnly>
        {
            [rClaimed.Id] = wd.AddDays(-1)
        };

        var act = () => PunchAssignmentPolicy.EnsureValid(emp, wd, proposed, recordsById, claimedElsewhere);
        var ex = act.Should().Throw<PunchAssignmentInvariantException>().Which;

        ex.Violations.Should().HaveCountGreaterThanOrEqualTo(6);
        ex.Message.Should().Contain("Asignación de marcajes inválida");
    }

    [Fact]
    public void InferredCheckType_ShouldMapPrimaryRolesOnly()
    {
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.CheckIn).Should().Be(CheckType.CheckIn);
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.Block2CheckIn).Should().Be(CheckType.CheckIn);
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.CheckOut).Should().Be(CheckType.CheckOut);
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.Block1CheckOut).Should().Be(CheckType.CheckOut);
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.Intermediate).Should().BeNull();
        PunchAssignmentPolicy.InferredCheckType(PunchAssignmentRole.DiscardedDoubleTap).Should().BeNull();
    }

    [Fact]
    public void PunchAssignment_ReassignAndEquivalence_ShouldWork()
    {
        var recordId = AttendanceRecordId.CreateNew();
        var emp = EmployeeId.From("E1");
        var t1 = new DateTime(2026, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 5, 10, 13, 0, 0, DateTimeKind.Utc);

        var a = PunchAssignment.Create(recordId, emp, new DateOnly(2026, 5, 10), PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic, t1);
        var b = PunchAssignment.Create(recordId, emp, new DateOnly(2026, 5, 10), PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic, t2);

        a.IsPosition.Should().BeTrue();
        a.IsEquivalentTo(b).Should().BeTrue();
        a.AssignedAt.Should().Be(t1);

        // No-op reassign should keep original AssignedAt
        a.Reassign(new DateOnly(2026, 5, 10), PunchAssignmentRole.CheckIn, PunchAssignmentOrigin.Automatic, t2);
        a.AssignedAt.Should().Be(t1);

        // Actual change updates fields and AssignedAt
        a.Reassign(new DateOnly(2026, 5, 11), PunchAssignmentRole.Intermediate, PunchAssignmentOrigin.Manual, t2);
        a.WorkDate.Should().Be(new DateOnly(2026, 5, 11));
        a.Role.Should().Be(PunchAssignmentRole.Intermediate);
        a.Origin.Should().Be(PunchAssignmentOrigin.Manual);
        a.AssignedAt.Should().Be(t2);
        a.IsPosition.Should().BeFalse();
        a.IsEquivalentTo(b).Should().BeFalse();
    }
}
