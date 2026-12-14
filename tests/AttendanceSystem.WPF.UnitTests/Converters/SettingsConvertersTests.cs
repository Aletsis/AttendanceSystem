using System.Globalization;
using System.Windows;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class SettingsConvertersTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Fact]
    public void ByteArrayToImageConverter_EmptyOrNullOrInvalidBytes_ReturnsNull()
    {
        var converter = new ByteArrayToImageConverter();

        converter.Convert(null!, typeof(object), null!, Culture).Should().BeNull();
        converter.Convert(Array.Empty<byte>(), typeof(object), null!, Culture).Should().BeNull();
        converter.Convert("not-bytes", typeof(object), null!, Culture).Should().BeNull();
        converter.Convert(new byte[] { 1, 2, 3, 4 }, typeof(object), null!, Culture).Should().BeNull();
    }

    [Fact]
    public void ByteArrayToImageConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new ByteArrayToImageConverter();
        var act = () => converter.ConvertBack(null!, typeof(byte[]), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }

    [Theory]
    [InlineData(WorkPeriodMode.Weekly, "Weekly", Visibility.Visible)]
    [InlineData(WorkPeriodMode.Fortnightly, "Fortnightly", Visibility.Visible)]
    [InlineData(WorkPeriodMode.Monthly, "Monthly", Visibility.Visible)]
    [InlineData(WorkPeriodMode.Weekly, "Monthly", Visibility.Collapsed)]
    [InlineData(WorkPeriodMode.Weekly, "InvalidMode", Visibility.Collapsed)]
    public void WorkPeriodModeToVisibilityConverter_MapsModes(
        WorkPeriodMode mode,
        string parameter,
        Visibility expected)
    {
        var converter = new WorkPeriodModeToVisibilityConverter();
        converter.Convert(mode, typeof(Visibility), parameter, Culture).Should().Be(expected);
    }

    [Fact]
    public void WorkPeriodModeToVisibilityConverter_NonModeOrNullParameter_ReturnsCollapsed()
    {
        var converter = new WorkPeriodModeToVisibilityConverter();
        converter.Convert("Weekly", typeof(Visibility), "Weekly", Culture).Should().Be(Visibility.Collapsed);
        converter.Convert(WorkPeriodMode.Weekly, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
    }

    [Fact]
    public void WorkPeriodModeToVisibilityConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new WorkPeriodModeToVisibilityConverter();
        var act = () => converter.ConvertBack(Visibility.Visible, typeof(WorkPeriodMode), "Weekly", Culture);
        act.Should().Throw<NotImplementedException>();
    }
}
