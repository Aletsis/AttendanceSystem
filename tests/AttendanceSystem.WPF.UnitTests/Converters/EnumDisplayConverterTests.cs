using System.Globalization;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Converters;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Converters;

public class EnumDisplayConverterTests
{
    private readonly EnumDisplayConverter _converter = new();
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static IEnumerable<object?[]> EnumCases() =>
    [
        [null, ""],
        [EmployeeStatus.Alta, "Alta"],
        [EmployeeStatus.Baja, "Baja"],
        [EmployeeStatus.BajaTemporal, "Baja temporal"],
        [EmployeeStatus.Vacaciones, "Vacaciones"],
        [EmployeeStatus.Incapacidad, "Incapacidad"],
        [Gender.Male, "Masculino"],
        [Gender.Female, "Femenino"],
        [ShiftType.Partido, "Partido / Doble turno"],
        [OvertimeCalculationMethod.NoRounding, "Sin redondeo"],
        [OvertimeCalculationMethod.RoundByHalfHour, "Medias horas"],
        [OvertimeCalculationMethod.RoundByHour, "Horas completas"],
        [OvertimeCapType.None, "Sin tope"],
        [OvertimeCapType.Daily, "Diario"],
        [OvertimeCapType.Period, "Por periodo"],
        [WorkPeriodMode.Weekly, "Semanal"],
        [WorkPeriodMode.Fortnightly, "Quincenal"],
        [WorkPeriodMode.Monthly, "Mensual"],
        [DeviceDownloadMethod.Sdk, "SDK (conexión directa)"],
        [DeviceDownloadMethod.Adms, "ADMS (el reloj envía)"],
        [DayOfWeek.Monday, "Lunes"],
        [DayOfWeek.Sunday, "Domingo"],
        [42, "42"]
    ];

    [Theory]
    [MemberData(nameof(EnumCases))]
    public void EnumDisplay_Text_MapsAllSupportedValues(object? value, string expected)
    {
        EnumDisplay.Text(value).Should().Be(expected);
        _converter.Convert(value!, typeof(string), null!, Culture).Should().Be(expected);
    }

    [Fact]
    public void ConvertBack_ThrowsNotSupportedException()
    {
        var act = () => _converter.ConvertBack("Alta", typeof(EmployeeStatus), null!, Culture);
        act.Should().Throw<NotSupportedException>();
    }
}
