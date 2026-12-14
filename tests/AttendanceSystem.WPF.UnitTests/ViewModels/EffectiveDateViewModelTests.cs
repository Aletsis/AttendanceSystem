using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Common;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class EffectiveDateViewModelTests
{
    [Fact]
    public async Task OnDialogOpened_SetsParametersAndComputesImpact()
    {
        var sut = new EffectiveDateViewModel();
        var impactDto = new RecalculationImpactDto(2, 5, DateTime.Today.AddDays(-5), DateTime.Today, null);
        Func<DateTime, Task<RecalculationImpactDto>> impactFunc = _ => Task.FromResult(impactDto);

        sut.OnDialogOpened(new DialogParameters
        {
            { "Title", "Fecha de vigencia" },
            { "Message", "Selecciona desde cuándo aplica" },
            { "Impact", impactFunc }
        });
        await Task.Delay(30);

        sut.Title.Should().Be("Fecha de vigencia");
        sut.Message.Should().Be("Selecciona desde cuándo aplica");
        sut.ImpactText.Should().Be(impactDto.Describe());
    }

    [Fact]
    public async Task EffectiveDate_WhenImpactThrows_DisplaysErrorText()
    {
        var sut = new EffectiveDateViewModel();
        Func<DateTime, Task<RecalculationImpactDto>> failing = _ => throw new InvalidOperationException("fallo");

        sut.OnDialogOpened(new DialogParameters { { "Impact", failing } });
        await Task.Delay(30);

        sut.ImpactText.Should().Contain("fallo");
    }

    [Fact]
    public void SaveAndCancelCommands_ReturnExpectedDialogResults()
    {
        var sut = new EffectiveDateViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.EffectiveDate = null;
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        var date = new DateTime(2026, 5, 1, 14, 30, 0);
        sut.EffectiveDate = date;
        sut.SaveCommand.CanExecute(null).Should().BeTrue();
        sut.SaveCommand.Execute(null);

        var okResult = getResult();
        okResult.Should().NotBeNull();
        okResult!.Result.Should().Be(ButtonResult.OK);
        okResult.Parameters.GetValue<DateTime>("EffectiveDate").Should().Be(date.Date);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
        sut.CanCloseDialog().Should().BeTrue();
    }
}
