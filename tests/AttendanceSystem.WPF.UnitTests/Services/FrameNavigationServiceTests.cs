using AttendanceSystem.Application.Authorization;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.Views.Auth;
using AttendanceSystem.WPF.Views.Dashboard;
using AttendanceSystem.WPF.Views.Settings;
using FluentAssertions;
using Moq;
using Prism.Navigation;
using Prism.Navigation.Regions;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class FrameNavigationServiceTests
{
    private readonly Mock<IRegionManager> _regionManagerMock = new();
    private readonly Mock<IRegionCollection> _regionsMock = new();
    private readonly Mock<IRegion> _mainRegionMock = new();
    private readonly Mock<IRegionNavigationService> _navServiceMock = new();
    private readonly Mock<IRegionNavigationJournal> _journalMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();
    private readonly Mock<IMessageService> _messageMock = new();

    public FrameNavigationServiceTests()
    {
        _navServiceMock.SetupGet(n => n.Journal).Returns(_journalMock.Object);
        _mainRegionMock.SetupGet(r => r.NavigationService).Returns(_navServiceMock.Object);
        _regionsMock.Setup(r => r.ContainsRegionWithName(FrameNavigationService.MainRegionName)).Returns(true);
        _regionsMock.SetupGet(r => r[FrameNavigationService.MainRegionName]).Returns(_mainRegionMock.Object);
        _regionManagerMock.SetupGet(m => m.Regions).Returns(_regionsMock.Object);
    }

    [Fact]
    public void NavigateTo_WithoutAuthService_RequestsRequestedView()
    {
        var sut = new FrameNavigationService(_regionManagerMock.Object);
        var parameters = new NavigationParameters { { "Id", 1 } };

        sut.NavigateTo<DashboardView>();
        sut.NavigateTo<DashboardView>(parameters);

        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(DashboardView)),
                It.IsAny<Action<NavigationResult>>(),
                It.Is<INavigationParameters>(p => p == null || p.Count == 0)),
            Times.Once);
        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(DashboardView)),
                It.IsAny<Action<NavigationResult>>(),
                parameters),
            Times.Once);
    }

    [Fact]
    public void NavigateTo_WhenUnauthenticated_RedirectsToLoginView()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(false);
        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object, _messageMock.Object);

        sut.NavigateTo(nameof(SettingsView));
        sut.NavigateTo(nameof(SettingsView), new NavigationParameters { { "k", "v" } });

        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(LoginView)),
                It.IsAny<Action<NavigationResult>>(),
                It.IsAny<INavigationParameters>()),
            Times.Exactly(2));
    }

    [Fact]
    public void NavigateTo_WhenAuthenticatedWithoutPermission_BlocksAndWarns()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(true);
        _authMock.Setup(a => a.HasPermission(Permissions.SettingsManage)).Returns(false);
        _messageMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object, _messageMock.Object);

        sut.NavigateTo(nameof(SettingsView));

        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                It.IsAny<string>(),
                It.IsAny<Uri>(),
                It.IsAny<Action<NavigationResult>>(),
                It.IsAny<INavigationParameters>()),
            Times.Never);
        _messageMock.Verify(m => m.ShowWarningAsync(It.Is<string>(s => s.Contains("permiso"))), Times.Once);
    }

    [Fact]
    public void NavigateTo_WhenAuthenticatedWithPermission_NavigatesWithParameters()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(true);
        _authMock.Setup(a => a.HasPermission(Permissions.SettingsManage)).Returns(true);
        var parameters = new NavigationParameters { { "Tab", "General" } };

        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object, _messageMock.Object);
        sut.NavigateTo(nameof(SettingsView), parameters);

        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(SettingsView)),
                It.IsAny<Action<NavigationResult>>(),
                parameters),
            Times.Once);
    }

    [Fact]
    public void CanGoBack_And_GoBack_DelegateToJournalWhenAuthenticated()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(true);
        _journalMock.SetupGet(j => j.CanGoBack).Returns(true);

        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object);

        sut.CanGoBack.Should().BeTrue();
        sut.GoBack();

        _journalMock.Verify(j => j.GoBack(), Times.Once);
    }

    [Fact]
    public void GoBack_WhenUnauthenticated_NavigatesToLogin()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(false);
        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object);

        sut.GoBack();

        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(LoginView)),
                It.IsAny<Action<NavigationResult>>(),
                It.IsAny<INavigationParameters>()),
            Times.Once);
        _journalMock.Verify(j => j.GoBack(), Times.Never);
    }

    [Fact]
    public void ResetTo_ClearsRegionAndJournalAndNavigates()
    {
        _authMock.SetupGet(a => a.IsAuthenticated).Returns(true);
        var sut = new FrameNavigationService(_regionManagerMock.Object, _authMock.Object);

        sut.ResetTo(nameof(DashboardView));

        _mainRegionMock.Verify(r => r.RemoveAll(), Times.Once);
        _journalMock.Verify(j => j.Clear(), Times.Once);
        _regionManagerMock.Verify(
            m => m.RequestNavigate(
                FrameNavigationService.MainRegionName,
                It.Is<Uri>(u => u.OriginalString == nameof(DashboardView)),
                It.IsAny<Action<NavigationResult>>(),
                It.IsAny<INavigationParameters>()),
            Times.Once);
    }
}
