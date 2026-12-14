using AttendanceSystem.Application.Features.Users.Commands.ChangeOwnPassword;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Auth;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ChangePasswordViewModelTests
{
    private readonly Mock<IMediator> _mediatorMock = new();

    [Fact]
    public async Task SaveCommand_WithEmptyFields_SetsValidationError()
    {
        var sut = new ChangePasswordViewModel(_mediatorMock.Object);

        sut.SaveCommand.Execute(null);
        await Task.Delay(20);

        sut.ErrorMessage.Should().Contain("contraseña actual y la nueva");
        _mediatorMock.Verify(m => m.Send(It.IsAny<ChangeOwnPasswordCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveCommand_WithMismatchedConfirmation_SetsValidationError()
    {
        var sut = new ChangePasswordViewModel(_mediatorMock.Object)
        {
            CurrentPassword = "old",
            NewPassword = "new1",
            ConfirmPassword = "new2"
        };

        sut.SaveCommand.Execute(null);
        await Task.Delay(20);

        sut.ErrorMessage.Should().Contain("confirmación no coincide");
    }

    [Fact]
    public async Task SaveCommand_WhenMediatorSucceeds_ClosesDialogWithOk()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<ChangeOwnPasswordCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var sut = new ChangePasswordViewModel(_mediatorMock.Object)
        {
            CurrentPassword = "old",
            NewPassword = "newPassword",
            ConfirmPassword = "newPassword"
        };
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.SaveCommand.Execute(null);
        await Task.Delay(30);

        sut.ErrorMessage.Should().BeNull();
        sut.CanCloseDialog().Should().BeTrue();
        getResult()?.Result.Should().Be(ButtonResult.OK);
    }

    [Fact]
    public async Task SaveCommand_WhenMediatorFails_SetsErrorMessage()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<ChangeOwnPasswordCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Contraseña actual incorrecta"));

        var sut = new ChangePasswordViewModel(_mediatorMock.Object)
        {
            CurrentPassword = "wrong",
            NewPassword = "newPassword",
            ConfirmPassword = "newPassword"
        };
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.SaveCommand.Execute(null);
        await Task.Delay(30);

        sut.ErrorMessage.Should().Be("Contraseña actual incorrecta");
        getResult().Should().BeNull();
    }

    [Fact]
    public void CancelCommand_ClosesDialogWithCancel()
    {
        var sut = new ChangePasswordViewModel(_mediatorMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.CancelCommand.Execute(null);

        getResult()?.Result.Should().Be(ButtonResult.Cancel);
    }
}
