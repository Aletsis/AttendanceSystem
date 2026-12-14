using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Common;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ReasonViewModelTests
{
    [Fact]
    public void OnDialogOpened_SetsTitleAndMessage()
    {
        var sut = new ReasonViewModel();
        sut.OnDialogOpened(new DialogParameters
        {
            { "Title", "Motivo del ajuste" },
            { "Message", "Explique por qué cambia el turno" }
        });

        sut.Title.Should().Be("Motivo del ajuste");
        sut.Message.Should().Be("Explique por qué cambia el turno");
        sut.CanCloseDialog().Should().BeTrue();
    }

    [Fact]
    public void SaveCommand_RequiresNonEmptyReasonAndTrimsResult()
    {
        var sut = new ReasonViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Reason = "   ";
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Reason = "  Permiso médico  ";
        sut.SaveCommand.CanExecute(null).Should().BeTrue();
        sut.SaveCommand.Execute(null);

        var result = getResult();
        result.Should().NotBeNull();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<string>("Reason").Should().Be("Permiso médico");
    }

    [Fact]
    public void CancelCommand_ClosesWithCancel()
    {
        var sut = new ReasonViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.CancelCommand.Execute(null);

        getResult()?.Result.Should().Be(ButtonResult.Cancel);
    }
}
