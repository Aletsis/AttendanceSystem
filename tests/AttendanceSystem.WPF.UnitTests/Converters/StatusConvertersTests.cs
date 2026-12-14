using System.Globalization;
using System.Windows.Media;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;
using MahApps.Metro.IconPacks;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class StatusConvertersTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Fact]
    public void SuccessToIconConverter_MapsBoolAndOtherValues()
    {
        var converter = new SuccessToIconConverter();

        converter.Convert(true, typeof(PackIconMaterialKind), null!, Culture)
            .Should().Be(PackIconMaterialKind.CheckCircle);
        converter.Convert(false, typeof(PackIconMaterialKind), null!, Culture)
            .Should().Be(PackIconMaterialKind.CloseCircle);
        converter.Convert(null!, typeof(PackIconMaterialKind), null!, Culture)
            .Should().Be(PackIconMaterialKind.HelpCircle);
        converter.Convert("unknown", typeof(PackIconMaterialKind), null!, Culture)
            .Should().Be(PackIconMaterialKind.HelpCircle);
    }

    [Fact]
    public void SuccessToIconConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new SuccessToIconConverter();
        var act = () => converter.ConvertBack(PackIconMaterialKind.CheckCircle, typeof(bool), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }

    [Fact]
    public void SuccessToBrushConverter_MapsBoolAndOtherValues()
    {
        var converter = new SuccessToBrushConverter();

        converter.Convert(true, typeof(Brush), null!, Culture).Should().Be(Brushes.Green);
        converter.Convert(false, typeof(Brush), null!, Culture).Should().Be(Brushes.Red);
        converter.Convert(null!, typeof(Brush), null!, Culture).Should().Be(Brushes.Gray);
        converter.Convert(123, typeof(Brush), null!, Culture).Should().Be(Brushes.Gray);
    }

    [Fact]
    public void SuccessToBrushConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new SuccessToBrushConverter();
        var act = () => converter.ConvertBack(Brushes.Green, typeof(bool), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }
}
