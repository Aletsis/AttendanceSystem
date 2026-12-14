using AttendanceSystem.Application.Authorization;
using AttendanceSystem.WPF.Services;
using FluentAssertions;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class WpfCurrentUserServiceTests
{
    [Fact]
    public void WhenNotRequestedByUser_ActsAsSystemWithoutIdentity()
    {
        var auth = new Mock<IAuthenticationStateService>();
        auth.SetupGet(a => a.IsAuthenticated).Returns(true);
        auth.SetupGet(a => a.CurrentUserId).Returns("u1");
        auth.SetupGet(a => a.CurrentUserName).Returns("admin");
        auth.SetupGet(a => a.CurrentUserRoles).Returns(new[] { AppRoles.Administrator });

        var scope = new WpfOperationScope { RequestedByUser = false };
        var sut = new WpfCurrentUserService(auth.Object, scope);

        sut.UserId.Should().BeNull();
        sut.UserName.Should().BeNull();
        sut.IsAuthenticated.Should().BeFalse();
        sut.Roles.Should().BeEmpty();
        sut.RequiresSignIn.Should().BeFalse();
    }

    [Fact]
    public void WhenRequestedByUser_ExposesAuthenticatedUserIdentity()
    {
        var auth = new Mock<IAuthenticationStateService>();
        auth.SetupGet(a => a.IsAuthenticated).Returns(true);
        auth.SetupGet(a => a.CurrentUserId).Returns("u1");
        auth.SetupGet(a => a.CurrentUserName).Returns("admin");
        auth.SetupGet(a => a.CurrentUserRoles).Returns(new[] { AppRoles.Administrator });

        var scope = new WpfOperationScope { RequestedByUser = true };
        var sut = new WpfCurrentUserService(auth.Object, scope);

        sut.UserId.Should().Be("u1");
        sut.UserName.Should().Be("admin");
        sut.IsAuthenticated.Should().BeTrue();
        sut.Roles.Should().ContainSingle().Which.Should().Be(AppRoles.Administrator);
        sut.RequiresSignIn.Should().BeTrue();
    }
}
