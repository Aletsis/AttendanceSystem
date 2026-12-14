using System.Collections.ObjectModel;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels;
using AttendanceSystem.WPF.Views.Dashboard;
using AttendanceSystem.WPF.Views.Employees;
using AttendanceSystem.WPF.Views.Settings;
using FluentAssertions;
using MahApps.Metro.IconPacks;
using Moq;
using Prism.Dialogs;
using Prism.Navigation.Regions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ShellViewModelTests
{
    private readonly Mock<IAuthenticationStateService> _authMock = new();
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IRegionManager> _regionManagerMock = new();
    private readonly Mock<IRestoreStateService> _restoreStateMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly ObservableCollection<ToastMessage> _toasts = new();

    public ShellViewModelTests()
    {
        _authMock.SetupGet(a => a.CurrentUserRoles).Returns(Array.Empty<string>());
        _restoreStateMock.SetupGet(r => r.CurrentState).Returns(MaintenanceState.Normal);
        _messageMock.SetupGet(m => m.Toasts).Returns(_toasts);
    }

    private ShellViewModel CreateSut() => new(
        _authMock.Object,
        _navMock.Object,
        _regionManagerMock.Object,
        _restoreStateMock.Object,
        _dialogMock.Object,
        _messageMock.Object);

    [Fact]
    public void InitialState_NormalMaintenance_HasNoMaintenanceBannerAndDefaultInitials()
    {
        var sut = CreateSut();

        sut.IsAuthenticated.Should().BeFalse();
        sut.UserName.Should().BeEmpty();
        sut.Initials.Should().Be("?");
        sut.MaintenanceMessage.Should().BeNull();
        sut.MaintenanceIsFailure.Should().BeFalse();
        sut.NavItems.Should().BeEmpty();
    }

    [Fact]
    public void InitialState_FailedMaintenance_SetsFailureBanner()
    {
        _restoreStateMock.SetupGet(r => r.CurrentState).Returns(MaintenanceState.Failed);

        var sut = CreateSut();

        sut.MaintenanceIsFailure.Should().BeTrue();
        sut.MaintenanceMessage.Should().Contain("mantenimiento");
    }

    [Fact]
    public void SessionChanged_BuildsMenuAccordingToPermissions()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(true);
        _authMock.SetupGet(a => a.CurrentUserName).Returns("alice");
        _authMock.SetupGet(a => a.CurrentUserRoles).Returns(new[] { AppRoles.User });
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(false);
        _authMock.Setup(a => a.HasPermission(Permissions.EmployeesView)).Returns(true);

        var sut = CreateSut();
        _authMock.Raise(a => a.SessionChanged += null, _authMock.Object, EventArgs.Empty);

        sut.IsAuthenticated.Should().BeTrue();
        sut.UserName.Should().Be("alice");
        sut.Initials.Should().Be("A");
        sut.RoleName.Should().Be(AppRoles.User);
        sut.NavItems.Select(n => n.ViewName).Should().Contain(nameof(DashboardView));
        sut.NavItems.Select(n => n.ViewName).Should().Contain(nameof(EmployeesView));
        sut.NavItems.Select(n => n.ViewName).Should().NotContain(nameof(SettingsView));
    }

    [Fact]
    public void Commands_NavigateLogoutDismissToastAndChangePassword_WorkAsExpected()
    {
        var sut = CreateSut();
        var item = new NavItem("Inicio", PackIconMaterialKind.Home, nameof(DashboardView));
        var toast = new ToastMessage("Guardado");
        _toasts.Add(toast);

        _authMock.Setup(a => a.LogoutAsync()).Returns(Task.CompletedTask);
        _dialogMock
            .Setup(d => d.ShowDialog("ChangePasswordDialog", null, It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
                cb.Invoke(new DialogResult(ButtonResult.OK)));
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        sut.NavigateCommand.Execute(item);
        sut.DismissToastCommand.Execute(toast);
        sut.ChangePasswordCommand.Execute(null);
        sut.LogoutCommand.Execute(null);

        _navMock.Verify(n => n.NavigateTo(nameof(DashboardView)), Times.Once);
        _toasts.Should().BeEmpty();
        _messageMock.Verify(m => m.ShowSuccessAsync(It.Is<string>(s => s.Contains("contraseña"))), Times.Once);
        _authMock.Verify(a => a.LogoutAsync(), Times.Once);
        _navMock.Verify(n => n.ResetTo(FrameNavigationService.LoginViewName), Times.Once);
    }

    [Fact]
    public void NavItem_HeaderFactory_SetsIsHeaderTrue()
    {
        var header = NavItem.Header("SISTEMA");
        header.IsHeader.Should().BeTrue();
        header.Title.Should().Be("SISTEMA");
        header.ViewName.Should().BeNull();
    }
}
