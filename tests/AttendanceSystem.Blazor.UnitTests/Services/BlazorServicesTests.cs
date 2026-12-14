using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Blazor.Server.Services;
using AttendanceSystem.Domain.Entities;
using AttendanceSystem.Infrastructure.Persistence;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace AttendanceSystem.Blazor.UnitTests.Services;

public class BlazorServicesTests
{
    #region GracefulShutdownService

    private static JobStorage? TryGetCurrentJobStorage()
    {
        try { return JobStorage.Current; }
        catch (InvalidOperationException) { return null; }
    }

    [Fact]
    public async Task GracefulShutdownService_StartStopAndLifecycleCallbacks_CompleteCleanly()
    {
        var logger = new Mock<ILogger<GracefulShutdownService>>();
        var stoppingCts = new CancellationTokenSource();
        var stoppedCts = new CancellationTokenSource();
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(stoppingCts.Token);
        lifetime.Setup(l => l.ApplicationStopped).Returns(stoppedCts.Token);

        var services = new ServiceCollection();
        services.AddScoped(_ => new AttendanceDbContext(new DbContextOptions<AttendanceDbContext>(), new Mock<MediatR.IPublisher>().Object));
        await using var sp = services.BuildServiceProvider();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ShutdownTimeoutSeconds"] = "5" })
            .Build();

        var prevStorage = TryGetCurrentJobStorage();
        try
        {
            var nullMonitoringStorage = new Mock<JobStorage>();
            nullMonitoringStorage.Setup(s => s.GetMonitoringApi()).Returns((IMonitoringApi)null!);
            JobStorage.Current = nullMonitoringStorage.Object;

            var svc = new GracefulShutdownService(logger.Object, lifetime.Object, sp, config);
            await svc.StartAsync(CancellationToken.None);

            stoppingCts.Cancel();
            stoppedCts.Cancel();

            await svc.StopAsync(CancellationToken.None);
        }
        finally
        {
            if (prevStorage != null) JobStorage.Current = prevStorage;
        }
    }

    [Fact]
    public async Task GracefulShutdownService_WithHangfireJobsAndScopeError_HandlesGracefully()
    {
        var logger = new Mock<ILogger<GracefulShutdownService>>();
        var stoppingCts = new CancellationTokenSource();
        var stoppedCts = new CancellationTokenSource();
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(stoppingCts.Token);
        lifetime.Setup(l => l.ApplicationStopped).Returns(stoppedCts.Token);

        // Mock service provider whose CreateScope throws to hit CloseActiveDatabaseConnectionsAsync catch
        var spMock = new Mock<IServiceProvider>();
        var scopeFactoryMock = new Mock<IServiceScopeFactory>();
        scopeFactoryMock.Setup(f => f.CreateScope()).Throws(new InvalidOperationException("Scope boom"));
        spMock.Setup(s => s.GetService(typeof(IServiceScopeFactory))).Returns(scopeFactoryMock.Object);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ShutdownTimeoutSeconds"] = "2" })
            .Build();

        // Mock Hangfire JobStorage with 0 processing jobs
        var monitoringMock = new Mock<IMonitoringApi>();
        monitoringMock.Setup(m => m.ProcessingJobs(0, int.MaxValue))
            .Returns(new JobList<ProcessingJobDto>(Array.Empty<KeyValuePair<string, ProcessingJobDto>>()));
        var storageMock = new Mock<JobStorage>();
        storageMock.Setup(s => s.GetMonitoringApi()).Returns(monitoringMock.Object);

        var prevStorage = TryGetCurrentJobStorage();
        try
        {
            JobStorage.Current = storageMock.Object;
            var svc = new GracefulShutdownService(logger.Object, lifetime.Object, spMock.Object, config);
            await svc.StartAsync(CancellationToken.None);

            stoppingCts.Cancel();
            stoppedCts.Cancel();
            await svc.StopAsync(CancellationToken.None);

            monitoringMock.Verify(m => m.ProcessingJobs(0, int.MaxValue), Times.AtLeastOnce);
        }
        finally
        {
            if (prevStorage != null) JobStorage.Current = prevStorage;
        }
    }

    [Fact]
    public async Task GracefulShutdownService_WhenHangfireMonitoringThrows_LogsWarningAndContinues()
    {
        var logger = new Mock<ILogger<GracefulShutdownService>>();
        var stoppingCts = new CancellationTokenSource();
        var stoppedCts = new CancellationTokenSource();
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.Setup(l => l.ApplicationStopping).Returns(stoppingCts.Token);
        lifetime.Setup(l => l.ApplicationStopped).Returns(stoppedCts.Token);

        await using var sp = new ServiceCollection().BuildServiceProvider();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ShutdownTimeoutSeconds"] = "2" })
            .Build();

        var storageMock = new Mock<JobStorage>();
        storageMock.Setup(s => s.GetMonitoringApi()).Throws(new Exception("Hangfire offline"));

        var prevStorage = TryGetCurrentJobStorage();
        try
        {
            JobStorage.Current = storageMock.Object;
            var svc = new GracefulShutdownService(logger.Object, lifetime.Object, sp, config);
            await svc.StartAsync(CancellationToken.None);
            stoppingCts.Cancel();
            stoppedCts.Cancel();
        }
        finally
        {
            if (prevStorage != null) JobStorage.Current = prevStorage;
        }
    }

    #endregion

    #region UpdateCheckerService

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public int CallCount { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            => _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(_handler(request));
        }
    }

    private static UpdateCheckerService CreateUpdateChecker(StubHttpMessageHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler, disposeHandler: false));
        var logger = new Mock<ILogger<UpdateCheckerService>>();
        return new UpdateCheckerService(factory.Object, logger.Object);
    }

    [Fact]
    public async Task UpdateCheckerService_NewerVersionWithExeAsset_CachesResultAndForceRefreshes()
    {
        var json = JsonSerializer.Serialize(new
        {
            tag_name = "v99.2.1",
            html_url = "https://github.com/Aletsis/AttendanceSystem/releases/tag/v99.2.1",
            body = "Notas del release",
            assets = new[]
            {
                new { name = "checksums.txt", browser_download_url = "https://example.com/checksums.txt" },
                new { name = "AttendanceSystem_Setup.exe", browser_download_url = "https://example.com/setup.exe" }
            }
        });

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var svc = CreateUpdateChecker(handler);

        var first = await svc.CheckForUpdatesAsync();
        first.IsUpdateAvailable.Should().BeTrue();
        first.LatestVersion.Should().Be("99.2.1");
        first.DownloadUrl.Should().Be("https://example.com/setup.exe");
        first.ReleaseNotes.Should().Be("Notas del release");
        handler.CallCount.Should().Be(1);

        // Second call hits cache
        var cached = await svc.CheckForUpdatesAsync();
        cached.Should().BeSameAs(first);
        handler.CallCount.Should().Be(1);

        // Force call bypasses cache
        var forced = await svc.CheckForUpdatesAsync(force: true);
        forced.IsUpdateAvailable.Should().BeTrue();
        handler.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task UpdateCheckerService_OlderVersionWithoutAssets_FallsBackToHtmlUrl()
    {
        var json = JsonSerializer.Serialize(new
        {
            tag_name = "v0.0.1",
            html_url = "https://github.com/Aletsis/AttendanceSystem/releases/tag/v0.0.1",
            body = "Old",
            assets = Array.Empty<object>()
        });

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var svc = CreateUpdateChecker(handler);
        var res = await svc.CheckForUpdatesAsync();
        res.IsUpdateAvailable.Should().BeFalse();
        res.DownloadUrl.Should().Be("https://github.com/Aletsis/AttendanceSystem/releases/tag/v0.0.1");
    }

    [Fact]
    public async Task UpdateCheckerService_EmptyTagAndInvalidTagAndHttpError_ReturnSafeDefaults()
    {
        // Empty tag_name
        var emptyTagHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"tag_name\":\"\"}", Encoding.UTF8, "application/json")
        });
        var res1 = await CreateUpdateChecker(emptyTagHandler).CheckForUpdatesAsync();
        res1.IsUpdateAvailable.Should().BeFalse();
        res1.LatestVersion.Should().Be("Desconocida");

        // Invalid version tag
        var invalidTagHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"tag_name\":\"not-a-version\"}", Encoding.UTF8, "application/json")
        });
        var res2 = await CreateUpdateChecker(invalidTagHandler).CheckForUpdatesAsync();
        res2.IsUpdateAvailable.Should().BeFalse();
        res2.LatestVersion.Should().Be("Error al conectar");

        // HTTP error
        var errorHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var res3 = await CreateUpdateChecker(errorHandler).CheckForUpdatesAsync();
        res3.IsUpdateAvailable.Should().BeFalse();
        res3.LatestVersion.Should().Be("Error al conectar");
    }

    #endregion

    #region BlazorCurrentUserService

    private sealed class TestAuthStateProvider : AuthenticationStateProvider
    {
        private readonly Func<Task<AuthenticationState>> _factory;
        public TestAuthStateProvider(Func<Task<AuthenticationState>> factory) => _factory = factory;
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => _factory();
    }

    [Fact]
    public void BlazorCurrentUserService_UsesHttpContextWhenAuthenticated()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "user-1"),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "Administrador"),
            new Claim(ClaimTypes.Role, "Supervisor")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var httpContext = new DefaultHttpContext { User = principal };
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.Setup(a => a.HttpContext).Returns(httpContext);

        var authProvider = new TestAuthStateProvider(() => throw new InvalidOperationException("Should not be called"));
        var svc = new BlazorCurrentUserService(authProvider, accessor.Object);

        svc.IsAuthenticated.Should().BeTrue();
        svc.UserId.Should().Be("user-1");
        svc.UserName.Should().Be("admin");
        svc.Roles.Should().BeEquivalentTo(new[] { "Administrador", "Supervisor" });
    }

    [Fact]
    public void BlazorCurrentUserService_FallsBackToAuthStateProvider_CompletedAndAsyncAndError()
    {
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.Setup(a => a.HttpContext).Returns((HttpContext?)null);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "u2"),
            new Claim(ClaimTypes.Name, "blazor-user"),
            new Claim(ClaimTypes.Role, "Usuario")
        }, "Blazor"));

        // Completed task branch
        var completedProvider = new TestAuthStateProvider(() => Task.FromResult(new AuthenticationState(principal)));
        var svc1 = new BlazorCurrentUserService(completedProvider, accessor.Object);
        svc1.IsAuthenticated.Should().BeTrue();
        svc1.UserId.Should().Be("u2");
        svc1.UserName.Should().Be("blazor-user");
        svc1.Roles.Should().Contain("Usuario");

        // Non-completed task branch
        var asyncProvider = new TestAuthStateProvider(async () =>
        {
            await Task.Yield();
            return new AuthenticationState(principal);
        });
        var svc2 = new BlazorCurrentUserService(asyncProvider, accessor.Object);
        svc2.IsAuthenticated.Should().BeTrue();
        svc2.UserName.Should().Be("blazor-user");

        // Exception branch
        var failingProvider = new TestAuthStateProvider(() => Task.FromException<AuthenticationState>(new InvalidOperationException("No circuit")));
        var svc3 = new BlazorCurrentUserService(failingProvider, accessor.Object);
        svc3.IsAuthenticated.Should().BeFalse();
        svc3.UserId.Should().BeNull();
        svc3.UserName.Should().BeNull();
        svc3.Roles.Should().BeEmpty();
    }

    #endregion

    #region IdentityRevalidatingAuthenticationStateProvider

    private sealed class TestableRevalidatingProvider : IdentityRevalidatingAuthenticationStateProvider
    {
        public TestableRevalidatingProvider(
            ILoggerFactory loggerFactory,
            IServiceScopeFactory scopeFactory,
            IOptions<IdentityOptions> optionsAccessor)
            : base(loggerFactory, scopeFactory, optionsAccessor) { }

        public TimeSpan Interval => RevalidationInterval;

        public Task<bool> ValidateAsync(AuthenticationState state, CancellationToken ct = default)
            => ValidateAuthenticationStateAsync(state, ct);
    }

    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        return new Mock<UserManager<ApplicationUser>>(
            store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
    }

    [Fact]
    public async Task IdentityRevalidatingProvider_CoversAllValidationBranches()
    {
        var userManagerMock = CreateUserManagerMock();
        var services = new ServiceCollection();
        services.AddSingleton(userManagerMock.Object);
        await using var sp = services.BuildServiceProvider();

        var identityOptions = Options.Create(new IdentityOptions());
        var provider = new TestableRevalidatingProvider(
            new LoggerFactory(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            identityOptions);

        provider.Interval.Should().Be(TimeSpan.FromMinutes(2));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(identityOptions.Value.ClaimsIdentity.SecurityStampClaimType, "stamp-1")
        }, "Test"));
        var authState = new AuthenticationState(principal);

        // 1. User not found -> false
        userManagerMock.Setup(u => u.GetUserAsync(principal)).ReturnsAsync((ApplicationUser?)null);
        (await provider.ValidateAsync(authState)).Should().BeFalse();

        // 2. Inactive user -> false
        var inactiveUser = new ApplicationUser { UserName = "inactive", IsActive = false };
        userManagerMock.Setup(u => u.GetUserAsync(principal)).ReturnsAsync(inactiveUser);
        (await provider.ValidateAsync(authState)).Should().BeFalse();

        // 3. Active user, security stamp supported & matches -> true
        var activeUser = new ApplicationUser { UserName = "active", IsActive = true };
        userManagerMock.Setup(u => u.GetUserAsync(principal)).ReturnsAsync(activeUser);
        userManagerMock.SetupGet(u => u.SupportsUserSecurityStamp).Returns(true);
        userManagerMock.Setup(u => u.GetSecurityStampAsync(activeUser)).ReturnsAsync("stamp-1");
        (await provider.ValidateAsync(authState)).Should().BeTrue();

        // 4. Active user, security stamp mismatch -> false
        userManagerMock.Setup(u => u.GetSecurityStampAsync(activeUser)).ReturnsAsync("stamp-2");
        (await provider.ValidateAsync(authState)).Should().BeFalse();

        // 5. Active user, security stamp not supported -> true
        userManagerMock.SetupGet(u => u.SupportsUserSecurityStamp).Returns(false);
        (await provider.ValidateAsync(authState)).Should().BeTrue();
    }

    #endregion

    #region HangfireDashboardAuthorizationFilter & UiPermissions

    [Fact]
    public void HangfireDashboardAuthorizationFilter_AuthorizesOnlyJobsViewHolders()
    {
        var filter = new HangfireDashboardAuthorizationFilter();
        var storage = new Mock<JobStorage>().Object;
        var options = new DashboardOptions();
        using var sp = new ServiceCollection().BuildServiceProvider();

        // Unauthenticated
        var anonHttp = new DefaultHttpContext { RequestServices = sp };
        var anonCtx = new AspNetCoreDashboardContext(storage, options, anonHttp);
        filter.Authorize(anonCtx).Should().BeFalse();

        // Authenticated without permission (Usuario)
        var userHttp = new DefaultHttpContext
        {
            RequestServices = sp,
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Usuario") }, "Test"))
        };
        filter.Authorize(new AspNetCoreDashboardContext(storage, options, userHttp)).Should().BeFalse();

        // Authenticated with Administrador
        var adminHttp = new DefaultHttpContext
        {
            RequestServices = sp,
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Administrador") }, "Test"))
        };
        filter.Authorize(new AspNetCoreDashboardContext(storage, options, adminHttp)).Should().BeTrue();
    }

    [Fact]
    public async Task UiPermissions_EvaluatesAuthenticatedAndUnauthenticatedUsers()
    {
        var anon = new ClaimsPrincipal(new ClaimsIdentity());
        var anonPerms = new UiPermissions(new TestAuthStateProvider(() => Task.FromResult(new AuthenticationState(anon))));
        (await anonPerms.HasAsync(Permissions.JobsView)).Should().BeFalse();

        var admin = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Administrador") }, "Test"));
        var adminPerms = new UiPermissions(new TestAuthStateProvider(() => Task.FromResult(new AuthenticationState(admin))));
        (await adminPerms.HasAsync(Permissions.JobsView)).Should().BeTrue();

        var basicUser = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "Usuario") }, "Test"));
        var userPerms = new UiPermissions(new TestAuthStateProvider(() => Task.FromResult(new AuthenticationState(basicUser))));
        (await userPerms.HasAsync(Permissions.JobsView)).Should().BeFalse();
    }

    #endregion
}
