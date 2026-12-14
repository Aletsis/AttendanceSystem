using System.Globalization;
using System.Windows.Media;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class BackupConvertersTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(512L, "512 B")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1048576L, "1 MB")]
    [InlineData(1073741824L, "1 GB")]
    [InlineData(1099511627776L, "1 TB")]
    public void BytesToSizeConverter_ConvertsExactUnits(long bytes, string expected)
    {
        var converter = new BytesToSizeConverter();
        converter.Convert(bytes, typeof(string), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void BytesToSizeConverter_FormatsFractionalValues()
    {
        var converter = new BytesToSizeConverter();
        var result = converter.Convert(1536L, typeof(string), null!, Culture);
        result.Should().Be($"{1.5:0.##} KB");
    }

    [Fact]
    public void BytesToSizeConverter_NonLongValue_ReturnsZeroBytes()
    {
        var converter = new BytesToSizeConverter();
        converter.Convert("not-a-number", typeof(string), null!, Culture).Should().Be("0 B");
        converter.Convert(null!, typeof(string), null!, Culture).Should().Be("0 B");
    }

    [Fact]
    public void BytesToSizeConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new BytesToSizeConverter();
        var act = () => converter.ConvertBack("1 KB", typeof(long), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }

    [Fact]
    public void BackupTypeToBrushConverter_MapsKnownAndUnknownValues()
    {
        var converter = new BackupTypeToBrushConverter();

        converter.Convert("Full", typeof(Brush), null!, Culture).Should().Be(Brushes.RoyalBlue);

        var snapshotBrush = converter.Convert(BackupDto.SafetySnapshotType, typeof(Brush), null!, Culture)
            .Should().BeOfType<SolidColorBrush>().Subject;
        snapshotBrush.Color.Should().Be(Color.FromRgb(0xD9, 0x8E, 0x04));

        converter.Convert("DatabaseOnly", typeof(Brush), null!, Culture).Should().Be(Brushes.Teal);
        converter.Convert(123, typeof(Brush), null!, Culture).Should().Be(Brushes.Gray);
        converter.Convert(null!, typeof(Brush), null!, Culture).Should().Be(Brushes.Gray);
    }

    [Fact]
    public void BackupTypeToBrushConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new BackupTypeToBrushConverter();
        var act = () => converter.ConvertBack(Brushes.Gray, typeof(string), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }

    [Theory]
    [InlineData("Full", "Completo")]
    [InlineData("DatabaseOnly", "Solo BD")]
    [InlineData(BackupDto.SafetySnapshotType, "Previo a restaurar")]
    [InlineData("CustomType", "CustomType")]
    public void BackupTypeToTextConverter_MapsStrings(string input, string expected)
    {
        var converter = new BackupTypeToTextConverter();
        converter.Convert(input, typeof(string), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void BackupTypeToTextConverter_NullReturnsEmpty()
    {
        var converter = new BackupTypeToTextConverter();
        converter.Convert(null!, typeof(string), null!, Culture).Should().Be(string.Empty);
    }

    [Fact]
    public void BackupTypeToTextConverter_ConvertBack_ThrowsNotImplementedException()
    {
        var converter = new BackupTypeToTextConverter();
        var act = () => converter.ConvertBack("Completo", typeof(string), null!, Culture);
        act.Should().Throw<NotImplementedException>();
    }
}
