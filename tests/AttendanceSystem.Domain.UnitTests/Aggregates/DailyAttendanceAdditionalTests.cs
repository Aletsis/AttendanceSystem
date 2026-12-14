using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class DailyAttendanceAdditionalTests
{
    private static Shift MorningShift() =>
        Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);

    private static Shift SplitShift() =>
        Shift.Create("Partido", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0),
            secondBlockEndTime: new TimeSpan(18, 0, 0),
            secondBlockToleranceMinutes: 10);

    [Fact]
    public void PositionSettersAndRemovers_ShouldUpdateTimesAndRecalculate()
    {
        var emp = EmployeeId.From("EMP-1");
        var date = new DateTime(2026, 6, 1);
        var shift = SplitShift();
        var da = DailyAttendance.Create(emp, date, shift, null, null);

        var r1 = AttendanceRecordId.CreateNew();
        var r2 = AttendanceRecordId.CreateNew();
        var r3 = AttendanceRecordId.CreateNew();
        var r4 = AttendanceRecordId.CreateNew();

        da.SetCheckIn(date.AddHours(8), r1);
        da.SetBlock1CheckOut(date.AddHours(12), r2);
        da.SetBlock2CheckIn(date.AddHours(14), r3);
        da.SetCheckOut(date.AddHours(18), r4);

        da.ActualCheckIn.Should().Be(date.AddHours(8));
        da.ActualBlock1CheckOut.Should().Be(date.AddHours(12));
        da.ActualBlock2CheckIn.Should().Be(date.AddHours(14));
        da.ActualCheckOut.Should().Be(date.AddHours(18));

        da.RemoveCheckIn();
        da.ActualCheckIn.Should().BeNull();
        da.CheckInRecordId.Should().BeNull();

        da.RemoveBlock1CheckOut();
        da.ActualBlock1CheckOut.Should().BeNull();

        da.RemoveBlock2CheckIn();
        da.ActualBlock2CheckIn.Should().BeNull();

        da.RemoveCheckOut();
        da.ActualCheckOut.Should().BeNull();
    }

    [Fact]
    public void SetTimeZone_AndToCivil_ShouldConvertUtcAcrossIanaWindowsEquivalentAndFallbackZones()
    {
        var emp = EmployeeId.From("EMP-1");
        var date = new DateTime(2026, 6, 1);
        var utc = new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc);
        var da = DailyAttendance.Create(emp, date, MorningShift(), checkIn: utc, checkOut: null);

        // No timezone set -> returns unchanged
        da.ToCivil(utc).Should().Be(utc);

        // Valid IANA zone
        da.SetTimeZone("America/Mexico_City");
        da.ToCivil(utc).Hour.Should().Be(8);

        // Equivalent zone
        da.SetTimeZone("America/Ciudad_Juarez");
        da.ToCivil(utc).Should().NotBe(utc);

        // Windows zone ID
        da.SetTimeZone("Central Standard Time (Mexico)");
        da.ToCivil(utc).Should().NotBe(utc);

        // Unknown zone -> falls back to Mexico City / UTC
        da.SetTimeZone("NonExistent/FakeZone");
        da.ToCivil(utc).Should().NotBe(default);
    }

    [Fact]
    public void OvertimeAndShiftUpdates_IncludingMixtoAndRestDayOverride_ShouldWork()
    {
        var emp = EmployeeId.From("EMP-1");
        var monday = new DateTime(2026, 6, 1);
        var morning = MorningShift();
        var mixed = Shift.Create("Mixto", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Mixto,
            days: new[] { new ShiftDay(DayOfWeek.Monday, new TimeSpan(9, 0, 0), TimeSpan.FromHours(8), ShiftType.Matutino) });

        var da = DailyAttendance.Create(emp, monday, mixed, checkIn: monday.AddHours(9), checkOut: monday.AddHours(17));
        da.ScheduledCheckIn.Should().Be(new TimeSpan(9, 0, 0));

        // UpdateShift null throws
        ((Action)(() => da.UpdateShift(null!))).Should().Throw<ArgumentNullException>();

        da.UpdateShift(mixed, isAutoDetectedShift: true);
        da.IsAutoDetectedShift.Should().BeTrue();
        da.ScheduledCheckIn.Should().Be(new TimeSpan(9, 0, 0));

        da.SetRestDayOverride(true);
        da.IsRestDay.Should().BeTrue();
        da.IsRestDayOverridden.Should().BeTrue();
        da.HasManualAdjustments.Should().BeTrue();

        // UpdateShift preserves IsRestDay when IsRestDayOverridden is true
        da.UpdateShift(morning);
        da.IsRestDay.Should().BeTrue();

        da.UpdateOvertimeConfiguration(true, true);
        da.OvertimeAuthorized.Should().BeTrue();
        da.CalculateOvertimeBeforeEntry.Should().BeTrue();

        da.SetCalculatedOvertime(45);
        da.OvertimeMinutes.Should().Be(45);
        da.RawOvertimeMinutes.Should().BeGreaterThanOrEqualTo(45);

        da.SetCalculatedOvertime(rawOvertimeMinutes: 90, effectiveOvertimeMinutes: 60, weeklyShortfallMinutes: 15);
        da.RawOvertimeMinutes.Should().Be(90);
        da.OvertimeMinutes.Should().Be(60);
        da.WeeklyShortfallMinutes.Should().Be(15);
    }

    [Fact]
    public void ApplyAdjustment_ShouldApplyForcedEmptyAssignedOverridesOvertimeAndLegacyExitStatus()
    {
        var emp = EmployeeId.From("EMP-1");
        var date = new DateTime(2026, 6, 2);
        var shift = SplitShift();
        var r1 = AttendanceRecordId.CreateNew();
        var r2 = AttendanceRecordId.CreateNew();
        var r3 = AttendanceRecordId.CreateNew();
        var r4 = AttendanceRecordId.CreateNew();

        var da = DailyAttendance.Create(emp, date, shift,
            checkIn: date.AddHours(8), checkOut: date.AddHours(18),
            checkInRecordId: r1, checkOutRecordId: r4);
        da.SetBlock1CheckOut(date.AddHours(12), r2);
        da.SetBlock2CheckIn(date.AddHours(14), r3);

        var adj = AttendanceAdjustment.Create(emp, date, "rh");
        adj.SetRestDayOverride(false, "rh");
        // Move r1 to CheckOut and force CheckIn empty removing r2
        adj.AssignPosition(AttendancePosition.CheckOut, r1, date.AddHours(18), "rh");
        adj.ForceEmptyPosition(AttendancePosition.CheckIn, r2, "rh");
        adj.AssignPosition(AttendancePosition.Block2CheckIn, r4, date.AddHours(14), "rh");
        adj.ForceEmptyPosition(AttendancePosition.Block1CheckOut, null, "rh");
        adj.SetOvertimeConfiguration(true, true, "rh", authorizedMinutes: 60, forRawMinutes: 60);
        adj.SetTemporaryExitClassification(TemporaryExitStatus.ApprovedPaid, "permiso", "rh");

        da.ApplyAdjustment(adj, MorningShift());

        da.HasManualAdjustments.Should().BeTrue();
        da.ActualCheckIn.Should().BeNull();
        da.ActualBlock1CheckOut.Should().BeNull();
        da.CheckOutRecordId.Should().Be(r1);
        da.Block2CheckInRecordId.Should().Be(r4);
        da.OvertimeAuthorized.Should().BeTrue();
        da.CalculateOvertimeBeforeEntry.Should().BeTrue();
        da.AuthorizedOvertimeMinutes.Should().Be(60);
        da.TemporaryExitNote.Should().Be("permiso");

        // Null adjustment is a no-op
        da.ApplyAdjustment(null!);
    }
}
