using System.Globalization;
using System.Windows;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class BooleanToVisibilityConverterTests
{
    private readonly BooleanToVisibilityConverter _converter = new();
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Fact]
    public void Convert_True_ReturnsVisible()
    {
        _converter.Convert(true, typeof(Visibility), null!, Culture).Should().Be(Visibility.Visible);
    }

    [Fact]
    public void Convert_FalseOrNonBool_ReturnsCollapsed()
    {
        _converter.Convert(false, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        _converter.Convert("true", typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        _converter.Convert(null!, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
    }

    [Fact]
    public void ConvertBack_Visible_ReturnsTrue()
    {
        _converter.ConvertBack(Visibility.Visible, typeof(bool), null!, Culture).Should().Be(true);
    }

    [Fact]
    public void ConvertBack_CollapsedHiddenOrNonVisibility_ReturnsFalse()
    {
        _converter.ConvertBack(Visibility.Collapsed, typeof(bool), null!, Culture).Should().Be(false);
        _converter.ConvertBack(Visibility.Hidden, typeof(bool), null!, Culture).Should().Be(false);
        _converter.ConvertBack("invalid", typeof(bool), null!, Culture).Should().Be(false);
    }
}
