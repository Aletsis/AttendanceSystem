using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Roster.Commands.GenerateRotationPattern;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.ViewModels.Employees;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class RotationSchemeEditorTests
{
    [Fact]
    public void SchemeTypeAndRestDayMode_UpdateLayoutFlagsAndLabels()
    {
        var sut = new RotationSchemeEditor();

        sut.SchemeType = RotationSchemeType.Rotativo3x8;
        sut.UsesRotatingShifts.Should().BeTrue();
        sut.UsesThirdShift.Should().BeTrue();
        sut.UsesBaseShift.Should().BeFalse();
        sut.Shift1Label.Should().Contain("mañana");

        sut.RestDayMode = RotationRestDayMode.AtEndOfCycle;
        sut.ShowRestDaysAfterShift.Should().BeTrue();
        sut.ShowFixedRestDays.Should().BeFalse();

        sut.RestDayMode = RotationRestDayMode.FromEmployeeProfile;
        sut.ShowFixedRestDays.Should().BeTrue();
        sut.FixedRestDaysLabel.Should().Contain("respaldo");

        sut.SchemeType = RotationSchemeType.Esquema24x48;
        sut.UsesBaseShift.Should().BeTrue();
        sut.BaseShiftLabel.Should().Contain("24 horas");
        sut.SchemeHint.Should().Contain("guardia de 24 horas");
    }

    [Fact]
    public void SelectSchemeFromName_MapsKnownNames()
    {
        var sut = new RotationSchemeEditor();

        sut.SelectSchemeFromName("Esquema 4x3 Planta");
        sut.SchemeType.Should().Be(RotationSchemeType.Esquema4x3);

        sut.SelectSchemeFromName("Guardia 24x48");
        sut.SchemeType.Should().Be(RotationSchemeType.Esquema24x48);

        sut.SelectSchemeFromName("Rotativo 2x8");
        sut.SchemeType.Should().Be(RotationSchemeType.Rotativo2x8);

        sut.SelectSchemeFromName("Rotativo 3x8");
        sut.SchemeType.Should().Be(RotationSchemeType.Rotativo3x8);
    }

    [Fact]
    public void IsIndefiniteAndFixedRestDays_SyncUnderlyingModel()
    {
        var sut = new RotationSchemeEditor();
        var shifts = new[]
        {
            new ShiftDto(Guid.NewGuid(), "M", TimeSpan.FromHours(6), TimeSpan.FromHours(14), 10, TimeSpan.FromHours(8), ShiftType.Matutino, new List<ShiftDayDto>(), false, 0),
            new ShiftDto(Guid.NewGuid(), "V", TimeSpan.FromHours(14), TimeSpan.FromHours(22), 10, TimeSpan.FromHours(8), ShiftType.Vespertino, new List<ShiftDayDto>(), false, 0),
            new ShiftDto(Guid.NewGuid(), "N", TimeSpan.FromHours(22), TimeSpan.FromHours(6), 10, TimeSpan.FromHours(8), ShiftType.Nocturno, new List<ShiftDayDto>(), false, 0)
        };

        sut.InitializeShifts(shifts);
        sut.Shifts.Should().HaveCount(3);

        sut.IsIndefinite = false;
        sut.EndDate.Should().NotBeNull();
        sut.IsIndefinite = true;
        sut.EndDate.Should().BeNull();

        sut.FixedRestDays.Single(d => d.Value == (int)DayOfWeek.Saturday).IsSelected = true;
        sut.Model.SelectedFixedRestDays.Should().Contain(DayOfWeek.Saturday);
    }
}
