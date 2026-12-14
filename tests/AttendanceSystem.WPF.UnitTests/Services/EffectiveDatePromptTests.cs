using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.WPF.Services;
using FluentAssertions;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class EffectiveDatePromptTests
{
    [Fact]
    public async Task AskEffectiveDateAsync_WhenOk_ReturnsChosenDate()
    {
        var chosenDate = new DateTime(2026, 4, 15);
        var dialogService = new Mock<IDialogService>();
        dialogService
            .Setup(d => d.ShowDialog(
                "EffectiveDateDialog",
                It.IsAny<IDialogParameters>(),
                It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, parameters, callback) =>
            {
                parameters.GetValue<string>("Title").Should().Be("Vigencia");
                parameters.GetValue<string>("Message").Should().Be("Elige fecha");
                var result = new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters { { "EffectiveDate", chosenDate } }
                };
                callback.Invoke(result);
            });

        var result = await dialogService.Object.AskEffectiveDateAsync(
            "Vigencia",
            "Elige fecha",
            _ => Task.FromResult(new RecalculationImpactDto(0, 0, DateTime.Today, DateTime.Today, null)));

        result.Should().Be(chosenDate);
    }

    [Fact]
    public async Task AskEffectiveDateAsync_WhenCancelled_ReturnsNull()
    {
        var dialogService = new Mock<IDialogService>();
        dialogService
            .Setup(d => d.ShowDialog(
                "EffectiveDateDialog",
                It.IsAny<IDialogParameters>(),
                It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, callback) =>
            {
                callback.Invoke(new DialogResult(ButtonResult.Cancel));
            });

        var result = await dialogService.Object.AskEffectiveDateAsync(
            "Vigencia",
            "Elige fecha",
            _ => Task.FromResult(new RecalculationImpactDto(0, 0, DateTime.Today, DateTime.Today, null)));

        result.Should().BeNull();
    }
}
