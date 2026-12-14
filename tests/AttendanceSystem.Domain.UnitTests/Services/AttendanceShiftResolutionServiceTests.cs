using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.Services;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Services;

public class AttendanceShiftResolutionServiceTests
{
    private static Employee MakeEmployee(ShiftType? shiftType, ShiftId? scheduleId = null, WeekDay? restDay = WeekDay.Domingo) =>
        Employee.Create(
            EmployeeId.From("EMP-1"),
            "Ana",
            "Lopez",
            "ana@test.com",
            null,
            new DateTime(2025, 1, 1),
            Gender.Female,
            BranchId.CreateNew(),
            DepartmentId.CreateNew(),
            PositionId.CreateNew(),
            shiftType,
            scheduleId,
            restDay);

    [Fact]
    public void Resolve_AdjustmentOverridesShiftAndRestDay_TakesHighestPrecedence()
    {
        var morning = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var evening = Shift.Create("Vespertino", new TimeSpan(14, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Vespertino);
        var emp = MakeEmployee(ShiftType.Matutino, morning.Id, WeekDay.Domingo);
        var monday = new DateTime(2026, 6, 1); // Monday

        var adj = AttendanceAdjustment.Create(emp.Id, monday, "rh", "Manual override");
        adj.SetRestDayOverride(true, "rh");
        adj.SetShiftOverride(evening.Id, "rh");

        var shifts = new Dictionary<ShiftId, Shift> { [morning.Id] = morning, [evening.Id] = evening };
        var result = AttendanceShiftResolutionService.Resolve(emp, monday, null, adj, shifts);

        result.Shift.Should().BeSameAs(evening);
        result.IsShiftOverridden.Should().BeTrue();
        result.IsRestDay.Should().BeTrue();
        result.IsRestDayOverridden.Should().BeTrue();
        result.IsAutoDetected.Should().BeFalse();
        result.Issue.Should().BeNull();
    }

    [Fact]
    public void Resolve_RotatingEmployee_UsesRosterOrAutoDetectsOrFallsBackToSchedule()
    {
        var morning = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var night = Shift.Create("Nocturno", new TimeSpan(22, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Nocturno);
        var emp = MakeEmployee(ShiftType.Rotativo, morning.Id, WeekDay.Domingo);
        var monday = new DateTime(2026, 6, 1);
        var shifts = new Dictionary<ShiftId, Shift> { [morning.Id] = morning, [night.Id] = night };

        // 1. With roster shift
        var roster = ShiftRoster.Create(emp.Id, monday, night.Id, isRestDay: false);
        var fromRoster = AttendanceShiftResolutionService.Resolve(emp, monday, roster, null, shifts);
        fromRoster.Shift.Should().BeSameAs(night);
        fromRoster.IsAutoDetected.Should().BeFalse();

        // 2. Without roster, with punches -> autodetect
        var autoDetected = AttendanceShiftResolutionService.Resolve(emp, monday, null, null, shifts,
            new[] { monday.AddHours(21).AddMinutes(55) });
        autoDetected.Shift.Should().BeSameAs(night);
        autoDetected.IsAutoDetected.Should().BeTrue();

        // 3. Without roster and without punches -> fallback to employee's ScheduleId
        var fallback = AttendanceShiftResolutionService.Resolve(emp, monday, null, null, shifts);
        fallback.Shift.Should().BeSameAs(morning);
        fallback.IsAutoDetected.Should().BeFalse();
    }

    [Fact]
    public void Resolve_EmployeeWithoutSchedule_AutoDetectsFromPunches()
    {
        var morning = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var emp = MakeEmployee(null, null, WeekDay.Domingo);
        var monday = new DateTime(2026, 6, 1);
        var shifts = new Dictionary<ShiftId, Shift> { [morning.Id] = morning };

        var res = AttendanceShiftResolutionService.Resolve(emp, monday, null, null, shifts, new[] { monday.AddHours(8) });
        res.Shift.Should().BeSameAs(morning);
        res.IsAutoDetected.Should().BeTrue();
    }

    [Fact]
    public void Resolve_MixedShift_HandlesDayShiftMissingDayInvalidDayShiftAndLegacyDay()
    {
        var morning = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);
        var evening = Shift.Create("Vespertino", new TimeSpan(14, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Vespertino);

        var dayMonday = ShiftDay.ForShift(DayOfWeek.Monday, morning);
        var dayTuesdayLegacy = new ShiftDay(DayOfWeek.Tuesday, new TimeSpan(22, 0, 0), TimeSpan.FromHours(8), ShiftType.Nocturno);
        var dayWednesdayMissingRef = ShiftDay.ForShift(DayOfWeek.Wednesday, evening);

        dayMonday.IsLegacy.Should().BeFalse();
        dayTuesdayLegacy.IsLegacy.Should().BeTrue();
        dayTuesdayLegacy.EndTime.Should().Be(new TimeSpan(6, 0, 0));

        var mixed = Shift.Create("Mixto 1", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Mixto,
            days: new[] { dayMonday, dayTuesdayLegacy, dayWednesdayMissingRef });

        // ShiftDay.ForShift rejects Mixto/Rotativo
        ((Action)(() => ShiftDay.ForShift(DayOfWeek.Thursday, mixed))).Should().Throw<DomainException>();

        var emp = MakeEmployee(ShiftType.Mixto, mixed.Id, WeekDay.Domingo);
        // Deliberately omit evening from availableShifts to trigger invalid/missing reference branch
        var shifts = new Dictionary<ShiftId, Shift> { [mixed.Id] = mixed, [morning.Id] = morning };

        // Monday: valid referenced day shift
        var mon = AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 1), null, null, shifts);
        mon.Shift.Should().BeSameAs(morning);
        mon.Issue.Should().BeNull();

        // Tuesday: legacy ShiftDay -> EffectiveFor + issue warning
        var tue = AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 2), null, null, shifts);
        tue.Shift.Should().NotBeNull();
        tue.Shift!.ShiftType.Should().Be(ShiftType.Nocturno);
        tue.Issue.Should().Contain("martes");

        // Wednesday: referenced shift not in dictionary -> null + issue
        var wed = AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 3), null, null, shifts);
        wed.Shift.Should().BeNull();
        wed.Issue.Should().Contain("miércoles");

        // Thursday, Friday, Saturday: missing day on non-rest day -> null + issue
        AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 4), null, null, shifts).Issue.Should().Contain("jueves");
        AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 5), null, null, shifts).Issue.Should().Contain("viernes");
        AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 6), null, null, shifts).Issue.Should().Contain("sábado");

        // Sunday: missing day on rest day -> null, no issue
        var sun = AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 7), null, null, shifts);
        sun.Shift.Should().BeNull();
        sun.IsRestDay.Should().BeTrue();
        sun.Issue.Should().BeNull();

        // Sunday overridden to workday -> issue mentions domingo
        var adjSun = AttendanceAdjustment.Create(emp.Id, new DateTime(2026, 6, 7), "rh", "work");
        adjSun.SetRestDayOverride(false, "rh");
        AttendanceShiftResolutionService.Resolve(emp, new DateTime(2026, 6, 7), null, adjSun, shifts).Issue.Should().Contain("domingo");
    }
}
