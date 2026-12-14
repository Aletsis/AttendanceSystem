using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Services;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Services;

public class DomainPoliciesTests
{
    [Fact]
    public void WorkPeriodCalculator_WeeklyFortnightlyAndMonthly_ShouldReturnExpectedBounds()
    {
        // Default null config -> Weekly starting Monday
        var (wStart, wEnd) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 3), null); // Wednesday
        wStart.Should().Be(new DateTime(2026, 6, 1));
        wEnd.Should().Be(new DateTime(2026, 6, 7));

        // Monthly starting on day 15
        var (m1Start, m1End) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 20), WorkPeriodMode.Monthly, DayOfWeek.Monday, 1, 16, 15);
        m1Start.Should().Be(new DateTime(2026, 6, 15));
        m1End.Should().Be(new DateTime(2026, 7, 14));

        var (m2Start, m2End) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 10), WorkPeriodMode.Monthly, DayOfWeek.Monday, 1, 16, 15);
        m2Start.Should().Be(new DateTime(2026, 5, 15));
        m2End.Should().Be(new DateTime(2026, 6, 14));

        // Fortnightly starting on days 5 and 20
        var (f1Start, f1End) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 3), WorkPeriodMode.Fortnightly, DayOfWeek.Monday, 5, 20, 1);
        f1Start.Should().Be(new DateTime(2026, 5, 20));
        f1End.Should().Be(new DateTime(2026, 6, 4));

        var (f2Start, f2End) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 10), WorkPeriodMode.Fortnightly, DayOfWeek.Monday, 5, 20, 1);
        f2Start.Should().Be(new DateTime(2026, 6, 5));
        f2End.Should().Be(new DateTime(2026, 6, 19));

        var (f3Start, f3End) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 25), WorkPeriodMode.Fortnightly, DayOfWeek.Monday, 5, 20, 1);
        f3Start.Should().Be(new DateTime(2026, 6, 20));
        f3End.Should().Be(new DateTime(2026, 7, 4));

        // With explicit SystemConfiguration
        var config = SystemConfiguration.CreateDefault();
        var (cStart, cEnd) = WorkPeriodCalculator.Containing(new DateTime(2026, 6, 3), config);
        cStart.Should().BeBefore(cEnd);
    }

    [Fact]
    public void DateRangePolicy_ValidateAndSlices_ShouldEnforceLimits()
    {
        DateRangePolicy.Validate(new DateTime(1999, 12, 31), new DateTime(2026, 1, 1), 30)
            .Should().Contain("posteriores");
        DateRangePolicy.Validate(new DateTime(2026, 1, 1), DateTime.Today.AddYears(2), 30)
            .Should().Contain("no pueden ser posteriores");
        DateRangePolicy.Validate(new DateTime(2026, 6, 10), new DateTime(2026, 6, 1), 30)
            .Should().Contain("anterior a la inicial");
        DateRangePolicy.Validate(new DateTime(2026, 6, 1), new DateTime(2026, 6, 20), 10)
            .Should().Contain("excede el máximo");
        DateRangePolicy.Validate(new DateTime(2026, 6, 1), new DateTime(2026, 6, 10), 10)
            .Should().BeNull();

        var slices = DateRangePolicy.Slices(new DateTime(2026, 6, 1), new DateTime(2026, 6, 25), 10).ToList();
        slices.Should().Equal(
            (new DateTime(2026, 6, 1), new DateTime(2026, 6, 10)),
            (new DateTime(2026, 6, 11), new DateTime(2026, 6, 20)),
            (new DateTime(2026, 6, 21), new DateTime(2026, 6, 25)));
    }

    [Fact]
    public void JornadaWindowPolicy_ShouldComputeExitAndEntryWindows()
    {
        var day = new DateTime(2026, 6, 1);
        JornadaWindowPolicy.ScheduledStart(day, new TimeSpan(8, 0, 0), true).Should().Be(day.AddHours(8));
        JornadaWindowPolicy.ScheduledStart(day, new TimeSpan(8, 0, 0), false).Should().BeNull();
        JornadaWindowPolicy.EntryWindowStart(day.AddHours(8)).Should().Be(day.AddHours(6));

        // Early arrival anchors to scheduledStart: 08:00 + 8h + 4h = 20:00
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(7.5), day.AddHours(8), TimeSpan.FromHours(8), null)
            .Should().Be(day.AddHours(20));

        // Late arrival anchors to checkIn: 09:00 + 8h + 4h = 21:00
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(9), day.AddHours(8), TimeSpan.FromHours(8), null)
            .Should().Be(day.AddHours(21));

        // Next jornada trims overtime allowance but respects scheduledEnd
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(8), day.AddHours(8), TimeSpan.FromHours(8), day.AddHours(18))
            .Should().Be(day.AddHours(18).AddTicks(-1));
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(8), day.AddHours(8), TimeSpan.FromHours(8), day.AddHours(15))
            .Should().Be(day.AddHours(16));

        // No daily workHours (weekly bank): 24h cap, cut by next jornada
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(8), null, TimeSpan.Zero, null)
            .Should().Be(day.AddHours(32));
        JornadaWindowPolicy.ExitWindowEnd(day.AddHours(8), null, TimeSpan.Zero, day.AddHours(22))
            .Should().Be(day.AddHours(22).AddTicks(-1));
    }

    [Fact]
    public void TimeZoneEquivalents_ShouldResolveMappedAndRejectUnknown()
    {
        TimeZoneEquivalents.TryFind(null, out _).Should().BeFalse();
        TimeZoneEquivalents.TryFind("  ", out _).Should().BeFalse();
        TimeZoneEquivalents.TryFind("Unknown/Zone", out _).Should().BeFalse();

        var found = TimeZoneEquivalents.TryFind("America/Ciudad_Juarez", out var zone);
        found.Should().BeTrue();
        zone.Should().NotBeNull();
    }
}
