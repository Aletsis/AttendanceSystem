using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Domain.Entities;
using AttendanceSystem.WPF.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class AuthenticationStateServiceTests
{
    private readonly Mock<UserManager<ApplicationUser>> _userManagerMock;
    private readonly Mock<IPasswordHasher<ApplicationUser>> _passwordHasherMock;
    private readonly AuthenticationStateService _sut;

    public AuthenticationStateServiceTests()
    {
        var storeMock = new Mock<IUserStore<ApplicationUser>>();
        _passwordHasherMock = new Mock<IPasswordHasher<ApplicationUser>>();

        _userManagerMock = new Mock<UserManager<ApplicationUser>>(
            storeMock.Object,
            null!,
            _passwordHasherMock.Object,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!);

        var serviceProviderMock = new Mock<IServiceProvider>();
        serviceProviderMock
            .Setup(p => p.GetService(typeof(UserManager<ApplicationUser>)))
            .Returns(_userManagerMock.Object);

        var scopeMock = new Mock<IServiceScope>();
        scopeMock.SetupGet(s => s.ServiceProvider).Returns(serviceProviderMock.Object);

        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);

        _sut = new AuthenticationStateService(scopeFactoryMock.Object);
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_SetsSessionStateAndRaisesEvent()
    {
        var user = new ApplicationUser
        {
            Id = "user-1",
            UserName = "admin",
            PasswordHash = "hashed",
            IsActive = true
        };

        _userManagerMock.Setup(m => m.FindByNameAsync("admin")).ReturnsAsync(user);
        _userManagerMock.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        _passwordHasherMock
            .Setup(h => h.VerifyHashedPassword(user, "hashed", "secret"))
            .Returns(PasswordVerificationResult.Success);
        _userManagerMock.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);
        _userManagerMock.Setup(m => m.GetRolesAsync(user)).ReturnsAsync(new List<string> { AppRoles.Administrator });

        var sessionChangedCount = 0;
        _sut.SessionChanged += (_, _) => sessionChangedCount++;

        var result = await _sut.LoginAsync("admin", "secret");

        result.Should().Be(LoginResult.Success);
        _sut.IsAuthenticated.Should().BeTrue();
        _sut.CurrentUserId.Should().Be("user-1");
        _sut.CurrentUserName.Should().Be("admin");
        _sut.CurrentUserRole.Should().Be(AppRoles.Administrator);
        _sut.CurrentUserRoles.Should().ContainSingle().Which.Should().Be(AppRoles.Administrator);
        _sut.HasPermission(Permissions.SettingsManage).Should().BeTrue();
        sessionChangedCount.Should().Be(1);
        _userManagerMock.Verify(m => m.ResetAccessFailedCountAsync(user), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_ByEmailFallbackAndRehashNeeded_ReturnsSuccess()
    {
        var user = new ApplicationUser
        {
            Id = "user-2",
            UserName = "hruser",
            Email = "hr@example.com",
            PasswordHash = "oldhash",
            IsActive = true
        };

        _userManagerMock.Setup(m => m.FindByNameAsync("hr@example.com")).ReturnsAsync((ApplicationUser?)null);
        _userManagerMock.Setup(m => m.FindByEmailAsync("hr@example.com")).ReturnsAsync(user);
        _userManagerMock.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        _passwordHasherMock
            .Setup(h => h.VerifyHashedPassword(user, "oldhash", "pass"))
            .Returns(PasswordVerificationResult.SuccessRehashNeeded);
        _userManagerMock.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);
        _userManagerMock.Setup(m => m.GetRolesAsync(user)).ReturnsAsync(new List<string> { AppRoles.HumanResources });

        var result = await _sut.LoginAsync("hr@example.com", "pass");

        result.Should().Be(LoginResult.Success);
        _sut.IsAuthenticated.Should().BeTrue();
        _sut.HasPermission(Permissions.EmployeesEditSchedule).Should().BeTrue();
        _sut.HasPermission(Permissions.SettingsManage).Should().BeFalse();
    }

    [Fact]
    public async Task LoginAsync_UserNotFoundOrInactive_ReturnsInvalidCredentials()
    {
        _userManagerMock.Setup(m => m.FindByNameAsync("missing")).ReturnsAsync((ApplicationUser?)null);
        _userManagerMock.Setup(m => m.FindByEmailAsync("missing")).ReturnsAsync((ApplicationUser?)null);

        (await _sut.LoginAsync("missing", "pw")).Should().Be(LoginResult.InvalidCredentials);

        var inactive = new ApplicationUser { Id = "u", UserName = "inactive", IsActive = false };
        _userManagerMock.Setup(m => m.FindByNameAsync("inactive")).ReturnsAsync(inactive);

        (await _sut.LoginAsync("inactive", "pw")).Should().Be(LoginResult.InvalidCredentials);
        _sut.IsAuthenticated.Should().BeFalse();
    }

    [Fact]
    public async Task LoginAsync_LockedOutUser_ReturnsLockedOut()
    {
        var user = new ApplicationUser { Id = "u", UserName = "locked", PasswordHash = "h", IsActive = true };
        _userManagerMock.Setup(m => m.FindByNameAsync("locked")).ReturnsAsync(user);
        _userManagerMock.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(true);

        var result = await _sut.LoginAsync("locked", "pw");

        result.Should().Be(LoginResult.LockedOut);
        _sut.IsAuthenticated.Should().BeFalse();
    }

    [Fact]
    public async Task LoginAsync_WrongPassword_RecordsFailureAndReturnsLockedOutWhenThresholdReached()
    {
        var user = new ApplicationUser { Id = "u", UserName = "john", PasswordHash = "h", IsActive = true };
        _userManagerMock.Setup(m => m.FindByNameAsync("john")).ReturnsAsync(user);
        _userManagerMock.SetupSequence(m => m.IsLockedOutAsync(user))
            .ReturnsAsync(false)
            .ReturnsAsync(false)
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        _passwordHasherMock
            .Setup(h => h.VerifyHashedPassword(user, "h", "wrong"))
            .Returns(PasswordVerificationResult.Failed);
        _userManagerMock.Setup(m => m.AccessFailedAsync(user)).ReturnsAsync(IdentityResult.Success);

        var firstAttempt = await _sut.LoginAsync("john", "wrong");
        var secondAttempt = await _sut.LoginAsync("john", "wrong");

        firstAttempt.Should().Be(LoginResult.InvalidCredentials);
        secondAttempt.Should().Be(LoginResult.LockedOut);
        _userManagerMock.Verify(m => m.AccessFailedAsync(user), Times.Exactly(2));
    }

    [Fact]
    public async Task LogoutAsync_ClearsSessionAndRaisesEvent()
    {
        var user = new ApplicationUser { Id = "u1", UserName = "admin", PasswordHash = "h", IsActive = true };
        _userManagerMock.Setup(m => m.FindByNameAsync("admin")).ReturnsAsync(user);
        _userManagerMock.Setup(m => m.IsLockedOutAsync(user)).ReturnsAsync(false);
        _passwordHasherMock.Setup(h => h.VerifyHashedPassword(user, "h", "pw")).Returns(PasswordVerificationResult.Success);
        _userManagerMock.Setup(m => m.ResetAccessFailedCountAsync(user)).ReturnsAsync(IdentityResult.Success);
        _userManagerMock.Setup(m => m.GetRolesAsync(user)).ReturnsAsync(new List<string> { AppRoles.Administrator });

        await _sut.LoginAsync("admin", "pw");

        var events = 0;
        _sut.SessionChanged += (_, _) => events++;

        await _sut.LogoutAsync();

        _sut.IsAuthenticated.Should().BeFalse();
        _sut.CurrentUserId.Should().BeNull();
        _sut.CurrentUserName.Should().BeNull();
        _sut.CurrentUserRole.Should().BeNull();
        _sut.CurrentUserRoles.Should().BeEmpty();
        _sut.HasPermission(Permissions.EmployeesView).Should().BeFalse();
        events.Should().Be(1);
    }
}
