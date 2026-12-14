using AttendanceSystem.Domain.Entities;
using AttendanceSystem.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class IdentityDataSeederTests
{
    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        return new Mock<UserManager<ApplicationUser>>(store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
    }

    private static Mock<RoleManager<IdentityRole>> CreateRoleManagerMock()
    {
        var store = new Mock<IRoleStore<IdentityRole>>();
        return new Mock<RoleManager<IdentityRole>>(store.Object, null!, null!, null!, null!);
    }

    [Fact]
    public async Task SeedAsync_CreatesRolesAndGeneratedPasswordAdmin_AndHandlesCreateFailure()
    {
        var userManager = CreateUserManagerMock();
        var roleManager = CreateRoleManagerMock();

        roleManager.Setup(r => r.RoleExistsAsync(It.IsAny<string>())).ReturnsAsync(false);
        roleManager.Setup(r => r.CreateAsync(It.IsAny<IdentityRole>())).ReturnsAsync(IdentityResult.Success);

        userManager.Setup(u => u.FindByNameAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser?)null);
        userManager.Setup(u => u.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.AddToRoleAsync(It.IsAny<ApplicationUser>(), "Administrador")).ReturnsAsync(IdentityResult.Success);

        var services = new ServiceCollection();
        services.AddSingleton(userManager.Object);
        services.AddSingleton(roleManager.Object);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();

        var credPath = Path.Combine(AppContext.BaseDirectory, IdentityDataSeeder.CredentialsFileName);
        try
        {
            await IdentityDataSeeder.SeedAsync(sp, NullLogger.Instance);
            userManager.Verify(u => u.AddToRoleAsync(It.IsAny<ApplicationUser>(), "Administrador"), Times.Once);
            File.Exists(credPath).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(credPath)) File.Delete(credPath);
        }

        // Failure path when CreateAsync fails
        userManager.Setup(u => u.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "weak password" }));
        await IdentityDataSeeder.SeedAsync(sp, NullLogger.Instance);
    }

    [Fact]
    public async Task ResetBuiltInAdminAsync_CreatesMissingAdmin_ResetsExistingAdmin_AndThrowsOnIdentityError()
    {
        var userManager = CreateUserManagerMock();
        var roleManager = CreateRoleManagerMock();

        roleManager.Setup(r => r.RoleExistsAsync(It.IsAny<string>())).ReturnsAsync(false);
        roleManager.Setup(r => r.CreateAsync(It.IsAny<IdentityRole>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.IsInRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(false);
        userManager.Setup(u => u.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.SetLockoutEndDateAsync(It.IsAny<ApplicationUser>(), null)).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.ResetAccessFailedCountAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);

        var services = new ServiceCollection();
        services.AddSingleton(userManager.Object);
        services.AddSingleton(roleManager.Object);
        using var sp = services.BuildServiceProvider();

        var credPath = Path.Combine(AppContext.BaseDirectory, IdentityDataSeeder.CredentialsFileName);
        try
        {
            // 1. Admin does not exist -> creates it
            userManager.Setup(u => u.FindByNameAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser?)null);
            var created = await IdentityDataSeeder.ResetBuiltInAdminAsync(sp, NullLogger.Instance);
            created.Password.Should().HaveLength(16);

            // 2. Admin exists -> resets password
            var existing = new ApplicationUser { UserName = "admin" };
            userManager.Setup(u => u.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(existing);
            userManager.Setup(u => u.GeneratePasswordResetTokenAsync(existing)).ReturnsAsync("tok");
            userManager.Setup(u => u.ResetPasswordAsync(existing, "tok", It.IsAny<string>())).ReturnsAsync(IdentityResult.Success);
            var reset = await IdentityDataSeeder.ResetBuiltInAdminAsync(sp, NullLogger.Instance);
            reset.UserName.Should().Be("admin");

            // 3. Identity failure throws InvalidOperationException
            userManager.Setup(u => u.ResetPasswordAsync(existing, "tok", It.IsAny<string>()))
                .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "bad token" }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => IdentityDataSeeder.ResetBuiltInAdminAsync(sp, NullLogger.Instance));
        }
        finally
        {
            if (File.Exists(credPath)) File.Delete(credPath);
        }
    }
}
