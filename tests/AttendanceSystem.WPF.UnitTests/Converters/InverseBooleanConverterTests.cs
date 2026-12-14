using System.Globalization;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class InverseBooleanConverterTests
{
    private readonly InverseBooleanConverter _converter = new();
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Convert_InvertsBoolean_ForBoolAndNullableBool(bool input, bool expected)
    {
        _converter.Convert(input, typeof(bool), null!, Culture).Should().Be(expected);
        _converter.Convert(input, typeof(bool?), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void Convert_NonBooleanTargetType_ThrowsInvalidOperationException()
    {
        var act = () => _converter.Convert(true, typeof(string), null!, Culture);
        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ConvertBack_InvertsBoolean_ForBoolAndNullableBool(bool input, bool expected)
    {
        _converter.ConvertBack(input, typeof(bool), null!, Culture).Should().Be(expected);
        _converter.ConvertBack(input, typeof(bool?), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void ConvertBack_NonBooleanTargetType_ThrowsInvalidOperationException()
    {
        var act = () => _converter.ConvertBack(false, typeof(int), null!, Culture);
        act.Should().Throw<InvalidOperationException>();
    }
}
