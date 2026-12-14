using AttendanceSystem.WPF.ViewModels.Employees;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DayToggleTests
{
    [Fact]
    public void Week_CreatesSevenDaysFromMondayToSundayWithShortNames()
    {
        var callbackCount = 0;
        var week = DayToggle.Week(() => callbackCount++);

        week.Should().HaveCount(7);
        week.First().Name.Should().Be("Lunes");
        week.First().Value.Should().Be(1);
        week.First().ShortName.Should().Be("Lun");
        week.Last().Name.Should().Be("Domingo");
        week.Last().Value.Should().Be(0);

        week[0].IsSelected = true;
        week[0].IsSelected = true; // no-op
        callbackCount.Should().Be(1);
    }
}
