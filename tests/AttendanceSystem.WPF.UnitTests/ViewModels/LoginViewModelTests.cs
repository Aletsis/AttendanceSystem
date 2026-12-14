using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Auth;
using FluentAssertions;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class LoginViewModelTests
{
    private readonly Mock<IAuthenticationStateService> _authMock = new();
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();

    [Fact]
    public void Username_RaisesPropertyChanged()
    {
        var sut = new LoginViewModel(_authMock.Object, _navMock.Object, _messageMock.Object);
        var changed = new List<string?>();
        sut.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        sut.Username = "admin";

        sut.Username.Should().Be("admin");
        changed.Should().Contain(nameof(LoginViewModel.Username));
    }

    [Fact]
    public async Task LoginCommand_WithMissingCredentials_ShowsErrorAndDoesNotCallAuth()
    {
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        var sut = new LoginViewModel(_authMock.Object, _navMock.Object, _messageMock.Object)
        {
            Username = "admin"
        };

        sut.LoginCommand.Execute(null);
        await Task.Delay(20);

        _messageMock.Verify(m => m.ShowErrorAsync(It.Is<string>(s => s.Contains("usuario y contraseña"))), Times.Once);
        _authMock.Verify(a => a.LoginAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task LoginCommand_WhenBusy_DoesNothing()
    {
        var sut = new LoginViewModel(_authMock.Object, _navMock.Object, _messageMock.Object)
        {
            Username = "admin",
            IsBusy = true
        };

        sut.LoginCommand.Execute(null);
        await Task.Delay(20);

        _messageMock.Verify(m => m.ShowErrorAsync(It.IsAny<string>()), Times.Never);
    }
}
