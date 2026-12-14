using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Services;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Services;

public class AttendanceValidationServiceTests
{
    private readonly AttendanceValidationService _sut = new();

    [Fact]
    public void IsValidCheckSequence_ShouldEnforceAlternatingChecks()
    {
        _sut.IsValidCheckSequence(CheckType.CheckIn, CheckType.CheckIn).Should().BeFalse();
        _sut.IsValidCheckSequence(CheckType.CheckOut, CheckType.CheckOut).Should().BeFalse();
        _sut.IsValidCheckSequence(CheckType.CheckIn, CheckType.CheckOut).Should().BeTrue();
        _sut.IsValidCheckSequence(CheckType.CheckOut, CheckType.CheckIn).Should().BeTrue();
    }

    [Fact]
    public void CalculateWorkedHours_ShouldSubtractBreaksFromTotalTime()
    {
        var checkIn = new DateTime(2026, 6, 1, 8, 0, 0);
        var checkOut = new DateTime(2026, 6, 1, 17, 0, 0);
        var breaks = new[]
        {
            (new DateTime(2026, 6, 1, 12, 0, 0), new DateTime(2026, 6, 1, 12, 45, 0)),
            (new DateTime(2026, 6, 1, 15, 0, 0), new DateTime(2026, 6, 1, 15, 15, 0))
        };

        var worked = _sut.CalculateWorkedHours(checkIn, checkOut, breaks);

        worked.Should().Be(TimeSpan.FromHours(8));
    }

    [Theory]
    [InlineData(8, 0, 8, 0, false)]
    [InlineData(8, 15, 8, 0, false)]
    [InlineData(8, 16, 8, 0, true)]
    public void IsLateArrival_ShouldRespectFifteenMinuteTolerance(int inHour, int inMin, int schedHour, int schedMin, bool expectedLate)
    {
        var checkIn = new DateTime(2026, 6, 1, inHour, inMin, 0);
        var scheduled = new TimeSpan(schedHour, schedMin, 0);

        _sut.IsLateArrival(checkIn, scheduled).Should().Be(expectedLate);
    }
}
