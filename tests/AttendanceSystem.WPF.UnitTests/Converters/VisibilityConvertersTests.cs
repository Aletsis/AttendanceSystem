using System.Globalization;
using System.Windows;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class VisibilityConvertersTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Fact]
    public void InverseBooleanToVisibilityConverter_InvertsTrueToCollapsed()
    {
        var converter = new InverseBooleanToVisibilityConverter();

        converter.Convert(true, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        converter.Convert(false, typeof(Visibility), null!, Culture).Should().Be(Visibility.Visible);
        converter.Convert(null!, typeof(Visibility), null!, Culture).Should().Be(Visibility.Visible);
    }

    [Fact]
    public void InverseBooleanToVisibilityConverter_ConvertBack_ThrowsNotSupportedException()
    {
        var converter = new InverseBooleanToVisibilityConverter();
        var act = () => converter.ConvertBack(Visibility.Visible, typeof(bool), null!, Culture);
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void NullToCollapsedConverter_CollapsesNullAndEmptyString()
    {
        var converter = new NullToCollapsedConverter();

        converter.Convert(null!, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        converter.Convert(string.Empty, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        converter.Convert("text", typeof(Visibility), null!, Culture).Should().Be(Visibility.Visible);
        converter.Convert(0, typeof(Visibility), null!, Culture).Should().Be(Visibility.Visible);
    }

    [Fact]
    public void NullToCollapsedConverter_ConvertBack_ThrowsNotSupportedException()
    {
        var converter = new NullToCollapsedConverter();
        var act = () => converter.ConvertBack(Visibility.Visible, typeof(object), null!, Culture);
        act.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(1, Visibility.Visible)]
    [InlineData(5, Visibility.Visible)]
    [InlineData(0, Visibility.Collapsed)]
    [InlineData(-1, Visibility.Collapsed)]
    public void CountToVisibilityConverter_ShowsOnlyWhenGreaterThanZero(int count, Visibility expected)
    {
        var converter = new CountToVisibilityConverter();
        converter.Convert(count, typeof(Visibility), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void CountToVisibilityConverter_NonInt_ReturnsCollapsed()
    {
        var converter = new CountToVisibilityConverter();
        converter.Convert(null!, typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
        converter.Convert("3", typeof(Visibility), null!, Culture).Should().Be(Visibility.Collapsed);
    }

    [Fact]
    public void CountToVisibilityConverter_ConvertBack_ThrowsNotSupportedException()
    {
        var converter = new CountToVisibilityConverter();
        var act = () => converter.ConvertBack(Visibility.Visible, typeof(int), null!, Culture);
        act.Should().Throw<NotSupportedException>();
    }
}
