using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Users.Commands.ChangeOwnPassword;
using AttendanceSystem.Application.Features.Users.Queries.GetUsers;
using AttendanceSystem.Domain.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Users;

public class UserHandlersTests
{
    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        return new Mock<UserManager<ApplicationUser>>(
            store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
    }

    [Fact]
    public async Task ChangeOwnPassword_CoversAuthValidationErrorsAndSuccess()
    {
        var userManager = CreateUserManagerMock();
        var currentUser = new Mock<ICurrentUserService>();
        var handler = new ChangeOwnPasswordCommandHandler(userManager.Object, currentUser.Object);

        // 1. Unauthenticated
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(false);
        (await handler.Handle(new ChangeOwnPasswordCommand("old", "new"), CancellationToken.None))
            .Error.Should().Contain("Inicie sesión");

        // 2. Empty new password
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUser.SetupGet(u => u.UserId).Returns("u1");
        (await handler.Handle(new ChangeOwnPasswordCommand("old", "  "), CancellationToken.None))
            .Error.Should().Contain("nueva contraseña");

        // 3. User not found
        userManager.Setup(m => m.FindByIdAsync("u1")).ReturnsAsync((ApplicationUser?)null);
        (await handler.Handle(new ChangeOwnPasswordCommand("old", "NewPass1!"), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        var user = new ApplicationUser { Id = "u1", UserName = "ana", Email = "ana@test.com", FullName = "Ana" };
        userManager.Setup(m => m.FindByIdAsync("u1")).ReturnsAsync(user);

        // 4. PasswordMismatch
        userManager.Setup(m => m.ChangePasswordAsync(user, "wrong", "NewPass1!"))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = nameof(IdentityErrorDescriber.PasswordMismatch), Description = "Mismatch" }));
        (await handler.Handle(new ChangeOwnPasswordCommand("wrong", "NewPass1!"), CancellationToken.None))
            .Error.Should().Contain("no es correcta");

        // 5. Other Identity error
        userManager.Setup(m => m.ChangePasswordAsync(user, "old", "weak"))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "PasswordTooShort", Description = "Too short." }));
        (await handler.Handle(new ChangeOwnPasswordCommand("old", "weak"), CancellationToken.None))
            .Error.Should().Contain("Too short");

        // 6. Success
        userManager.Setup(m => m.ChangePasswordAsync(user, "old", "NewPass1!")).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(m => m.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);

        var ok = await handler.Handle(new ChangeOwnPasswordCommand("old", "NewPass1!"), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        user.LastModifiedAt.Should().NotBeNull();
        userManager.Verify(m => m.UpdateAsync(user), Times.Once);
    }

    [Fact]
    public async Task GetUsers_ReturnsMappedUsersWithRoles()
    {
        var userManager = CreateUserManagerMock();
        var u1 = new ApplicationUser { Id = "1", UserName = "admin", Email = "admin@test.com", FullName = "Admin User", IsActive = true };
        var u2 = new ApplicationUser { Id = "2", UserName = null, Email = null, FullName = "Guest", IsActive = false };

        userManager.SetupGet(m => m.Users).Returns(new[] { u1, u2 }.AsQueryable());
        userManager.Setup(m => m.GetRolesAsync(u1)).ReturnsAsync(new List<string> { "Administrador" });
        userManager.Setup(m => m.GetRolesAsync(u2)).ReturnsAsync(new List<string>());

        var handler = new GetUsersQueryHandler(userManager.Object);
        var result = await handler.Handle(new GetUsersQuery(), CancellationToken.None);

        result.Should().HaveCount(2);
        result[0].UserName.Should().Be("admin");
        result[0].Roles.Should().Contain("Administrador");
        result[1].UserName.Should().BeEmpty();
        result[1].IsActive.Should().BeFalse();
    }
}
