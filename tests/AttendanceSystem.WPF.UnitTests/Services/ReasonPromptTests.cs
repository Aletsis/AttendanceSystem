using AttendanceSystem.WPF.Services;
using FluentAssertions;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class ReasonPromptTests
{
    [Fact]
    public async Task AskReasonAsync_WhenOk_ReturnsEnteredReason()
    {
        var dialogService = new Mock<IDialogService>();
        dialogService
            .Setup(d => d.ShowDialog(
                "ReasonDialog",
                It.IsAny<IDialogParameters>(),
                It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, parameters, callback) =>
            {
                parameters.GetValue<string>("Title").Should().Be("Motivo");
                parameters.GetValue<string>("Message").Should().Be("Indica motivo");
                var result = new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters { { "Reason", "Ajuste autorizado" } }
                };
                callback.Invoke(result);
            });

        var reason = await dialogService.Object.AskReasonAsync("Motivo", "Indica motivo");

        reason.Should().Be("Ajuste autorizado");
    }

    [Fact]
    public async Task AskReasonAsync_WhenCancelled_ReturnsNull()
    {
        var dialogService = new Mock<IDialogService>();
        dialogService
            .Setup(d => d.ShowDialog(
                "ReasonDialog",
                It.IsAny<IDialogParameters>(),
                It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, callback) =>
            {
                callback.Invoke(new DialogResult(ButtonResult.Cancel));
            });

        var reason = await dialogService.Object.AskReasonAsync("Motivo", "Indica motivo");

        reason.Should().BeNull();
    }
}
