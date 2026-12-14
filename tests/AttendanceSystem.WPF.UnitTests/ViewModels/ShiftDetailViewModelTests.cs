using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Shifts;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ShiftDetailViewModelTests
{
    [Fact]
    public void StandardShift_CalculatesWorkHoursAndReturnsParameters()
    {
        var sut = new ShiftDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.IsStandardShift.Should().BeTrue();
        sut.Days.Should().HaveCount(7);
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Name = "Matutino";
        sut.StartDateTime = DateTime.Today.AddHours(8);
        sut.EndDateTime = DateTime.Today.AddHours(16);
        sut.ToleranceMinutes = 10;
        sut.SaveCommand.CanExecute(null).Should().BeTrue();

        sut.SaveCommand.Execute(null);

        var result = getResult();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<TimeSpan>("StartTime").Should().Be(TimeSpan.FromHours(8));
        result.Parameters.GetValue<TimeSpan>("WorkHours").Should().Be(TimeSpan.FromHours(8));
        result.Parameters.GetValue<ShiftType>("ShiftType").Should().Be(ShiftType.Matutino);
    }

    [Fact]
    public void FlexibleAndSplitShiftModes_ToggleFlagsAndReturnExpectedParameters()
    {
        var sut = new ShiftDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.Name = "Flex Semanal";
        sut.SelectedShiftType = sut.ShiftTypes.First(t => t.Key == ShiftType.Flexible);
        sut.IsFlexibleShift.Should().BeTrue();
        sut.IsWeeklyFlexibleMode = true;
        sut.IsDailyFlexibleMode.Should().BeFalse();
        sut.WeeklyHours = 42;
        sut.HasEntryWindow = false;

        sut.SaveCommand.Execute(null);
        var flexResult = getResult()!;
        flexResult.Parameters.GetValue<TimeSpan?>("WeeklyWorkHours").Should().Be(TimeSpan.FromHours(42));
        flexResult.Parameters.GetValue<bool>("HasEntryWindow").Should().BeFalse();

        sut.SelectedShiftType = sut.ShiftTypes.First(t => t.Key == ShiftType.Partido);
        sut.IsSplitShift.Should().BeTrue();
        sut.SecondBlockStartDateTime = DateTime.Today.AddHours(16);
        sut.SecondBlockEndDateTime = DateTime.Today.AddHours(20);
        sut.SecondBlockToleranceMinutes = 5;

        sut.SaveCommand.Execute(null);
        var splitResult = getResult()!;
        splitResult.Parameters.GetValue<TimeSpan?>("SecondBlockStartTime").Should().Be(TimeSpan.FromHours(16));
        splitResult.Parameters.GetValue<int?>("SecondBlockToleranceMinutes").Should().Be(5);
    }

    [Fact]
    public void MixedShift_BlocksSaveWhenDaysAreMissingAndSucceedsWhenAll7Configured()
    {
        var matId = Guid.NewGuid();
        var available = new[]
        {
            new ShiftDto(matId, "M", new TimeSpan(8, 0, 0), new TimeSpan(16, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino, new List<ShiftDayDto>(), false, 0)
        };

        var sut = new ShiftDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);
        sut.OnDialogOpened(new DialogParameters { { "AvailableShifts", available } });

        sut.Name = "Mixto 1";
        sut.SelectedShiftType = sut.ShiftTypes.First(t => t.Key == ShiftType.Mixto);
        sut.IsMixedShift.Should().BeTrue();

        // Save with missing days should NOT close dialog and should set MixedScheduleMessage
        sut.SaveCommand.Execute(null);
        getResult().Should().BeNull();
        sut.MixedScheduleMessage.Should().NotBeNullOrWhiteSpace();

        foreach (var day in sut.Days)
        {
            day.Type = ShiftType.Matutino;
            day.DayShiftId = matId;
        }

        sut.SaveCommand.Execute(null);
        var result = getResult();
        result.Should().NotBeNull();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<List<ShiftDayDto>>("Days").Should().HaveCount(7);
    }

    [Fact]
    public void OnDialogOpened_LegacyRotativo_MapsToMatutino()
    {
        var id = Guid.NewGuid();
        var sut = new ShiftDetailViewModel();
        sut.OnDialogOpened(new DialogParameters
        {
            { "ShiftId", id },
            { "Name", "Antiguo" },
            { "ToleranceMinutes", 5 },
            { "ShiftType", ShiftType.Rotativo },
            { "StartTime", TimeSpan.FromHours(7) },
            { "WorkHours", TimeSpan.FromHours(8) }
        });

        sut.Title.Should().Be("Editar Turno");
        sut.SelectedShiftType.Key.Should().Be(ShiftType.Matutino);
    }
}
