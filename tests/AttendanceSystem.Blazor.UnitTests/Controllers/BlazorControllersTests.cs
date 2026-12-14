using System.Security.Claims;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.RecordAttendance;
using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.Application.Features.Backup.Commands;
using AttendanceSystem.Application.Features.Configuration.Services;
using AttendanceSystem.Application.Features.ExternalEmployees;
using AttendanceSystem.Application.Features.ExternalEmployees.Commands;
using AttendanceSystem.Application.Features.ExternalEmployees.Queries;
using AttendanceSystem.Blazor.Server.Controllers;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Entities;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace AttendanceSystem.Blazor.UnitTests.Controllers;

public class BlazorControllersTests
{
    private static ControllerContext CreateControllerContext(string? role = "Administrador", string? apiKeyHeader = null)
    {
        var httpContext = new DefaultHttpContext();
        if (role != null)
        {
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "test-admin"),
                new Claim(ClaimTypes.Role, role)
            }, "TestAuth"));
        }

        if (apiKeyHeader != null)
        {
            httpContext.Request.Headers["x-api-key"] = apiKeyHeader;
        }

        return new ControllerContext { HttpContext = httpContext };
    }

    #region ExternalEmployeesController

    [Fact]
    public async Task ExternalEmployeesController_CoversAllCrudSuccessAndFailurePaths()
    {
        var sender = new Mock<ISender>();
        var logger = new Mock<ILogger<ExternalEmployeesController>>();
        var controller = new ExternalEmployeesController(sender.Object, logger.Object);

        var id = Guid.NewGuid();
        var dto = new ExternalEmployeeDto
        {
            Id = id,
            BranchCode = "BR1",
            EmployeeNumber = "1001",
            FirstName = "Juan",
            LastName = "Perez",
            FullName = "Juan Perez",
            Email = "a@b.com",
            PhoneNumber = "555",
            Position = "Dev",
            Department = "TI",
            Status = EmployeeStatus.Alta,
            CardNumber = "C1"
        };

        // GetAll success & failure
        sender.Setup(s => s.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Success(new[] { dto }));
        (await controller.GetAll("BR1", "Juan")).Should().BeOfType<OkObjectResult>();

        sender.Setup(s => s.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Failure("err"));
        (await controller.GetAll(null, null)).Should().BeOfType<BadRequestObjectResult>();

        // GetById success & failure
        sender.Setup(s => s.Send(It.IsAny<GetExternalEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(dto));
        (await controller.GetById(id)).Should().BeOfType<OkObjectResult>();

        sender.Setup(s => s.Send(It.IsAny<GetExternalEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("not found"));
        (await controller.GetById(id)).Should().BeOfType<NotFoundObjectResult>();

        // Create success & failure
        var createCmd = new CreateExternalEmployeeCommand("BR1", "1001", "Juan", "Perez");
        sender.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(dto));
        (await controller.Create(createCmd)).Should().BeOfType<CreatedAtActionResult>();

        sender.Setup(s => s.Send(createCmd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("dup"));
        (await controller.Create(createCmd)).Should().BeOfType<BadRequestObjectResult>();

        // Update success & failure
        var updateReq = new UpdateExternalEmployeeRequest
        {
            BranchId = "BR1",
            EmployeeNumber = "1001",
            FirstName = "Juan",
            LastName = "Perez",
            Email = "a@b.com",
            PhoneNumber = "555",
            Position = "Dev",
            Department = "TI",
            Status = EmployeeStatus.Alta,
            CardNumber = "C1"
        };
        sender.Setup(s => s.Send(It.IsAny<UpdateExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(dto));
        (await controller.Update(id, updateReq)).Should().BeOfType<OkObjectResult>();

        sender.Setup(s => s.Send(It.IsAny<UpdateExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Failure("bad"));
        (await controller.Update(id, updateReq)).Should().BeOfType<BadRequestObjectResult>();

        // Delete success & failure
        sender.Setup(s => s.Send(It.IsAny<DeleteExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        (await controller.Delete(id)).Should().BeOfType<NoContentResult>();

        sender.Setup(s => s.Send(It.IsAny<DeleteExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("cannot delete"));
        (await controller.Delete(id)).Should().BeOfType<BadRequestObjectResult>();
    }

    #endregion

    #region AccountController

    private static (AccountController Controller, Mock<UserManager<ApplicationUser>> UserManager, Mock<SignInManager<ApplicationUser>> SignInManager) CreateAccountController()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        var userManager = new Mock<UserManager<ApplicationUser>>(
            store.Object, null!, null!, null!, null!, null!, null!, null!, null!);

        var contextAccessor = new Mock<IHttpContextAccessor>();
        var claimsFactory = new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var options = Options.Create(new IdentityOptions());
        var signInLogger = new Mock<ILogger<SignInManager<ApplicationUser>>>();
        var schemes = new Mock<IAuthenticationSchemeProvider>();
        var confirmation = new Mock<IUserConfirmation<ApplicationUser>>();

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object, contextAccessor.Object, claimsFactory.Object, options, signInLogger.Object, schemes.Object, confirmation.Object);

        var authService = new Mock<AttendanceSystem.Application.Abstractions.IAuthenticationService>();
        var logger = new Mock<ILogger<AccountController>>();

        var controller = new AccountController(signInManager.Object, userManager.Object, authService.Object, logger.Object);
        return (controller, userManager, signInManager);
    }

    [Fact]
    public async Task AccountController_LoginAndLogout_CoversAllBranches()
    {
        var (controller, userManager, signInManager) = CreateAccountController();

        // 1. Invalid ModelState
        controller.ModelState.AddModelError("Username", "Required");
        var invalidRes = await controller.Login(new AccountController.LoginRequest());
        invalidRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("/login?error=");
        controller.ModelState.Clear();

        // 2. Inactive user found by email
        userManager.Setup(u => u.FindByNameAsync("inactive@test.com")).ReturnsAsync((ApplicationUser?)null);
        userManager.Setup(u => u.FindByEmailAsync("inactive@test.com")).ReturnsAsync(new ApplicationUser { UserName = "u", IsActive = false });
        var inactiveRes = await controller.Login(new AccountController.LoginRequest { Username = "inactive@test.com", Password = "pw" });
        inactiveRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("inactiva");

        // 3. Active user -> SignIn succeeded
        userManager.Setup(u => u.FindByNameAsync("admin")).ReturnsAsync(new ApplicationUser { UserName = "admin", IsActive = true });
        signInManager.Setup(s => s.PasswordSignInAsync("admin", "good", true, true))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        var okRes = await controller.Login(new AccountController.LoginRequest { Username = "admin", Password = "good", ReturnUrl = "/dashboard" });
        okRes.Should().BeOfType<LocalRedirectResult>().Which.Url.Should().Be("/dashboard");

        // 4. Locked out
        signInManager.Setup(s => s.PasswordSignInAsync("admin", "bad", true, true))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);
        var lockedRes = await controller.Login(new AccountController.LoginRequest { Username = "admin", Password = "bad" });
        lockedRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("bloqueada");

        // 5. Invalid credentials
        signInManager.Setup(s => s.PasswordSignInAsync("admin", "wrong", true, true))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        var failRes = await controller.Login(new AccountController.LoginRequest { Username = "admin", Password = "wrong" });
        failRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("Credenciales");

        // 6. Exception
        userManager.Setup(u => u.FindByNameAsync("boom")).ThrowsAsync(new Exception("DB error"));
        var errRes = await controller.Login(new AccountController.LoginRequest { Username = "boom", Password = "pw" });
        errRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("Error");

        // 7. Logout
        signInManager.Setup(s => s.SignOutAsync()).Returns(Task.CompletedTask);
        var logoutRes = await controller.Logout();
        logoutRes.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("/login");
    }

    #endregion

    #region BackupController

    [Fact]
    public async Task BackupController_DownloadAndUpload_CoversAllBranches()
    {
        var backupService = new Mock<IBackupService>();
        var mediator = new Mock<IMediator>();
        var logger = new Mock<ILogger<BackupController>>();
        var controller = new BackupController(backupService.Object, mediator.Object, logger.Object)
        {
            ControllerContext = CreateControllerContext()
        };

        // Download empty name
        (await controller.DownloadBackup("  ")).Should().BeOfType<BadRequestObjectResult>();

        // Download missing file
        backupService.Setup(b => b.GetBackupFilePathAsync("missing.bak", It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        (await controller.DownloadBackup("missing.bak")).Should().BeOfType<NotFoundObjectResult>();

        // Download existing file
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "backup-bytes");
            backupService.Setup(b => b.GetBackupFilePathAsync("ok.bak", It.IsAny<CancellationToken>()))
                .ReturnsAsync(tempFile);
            var fileRes = await controller.DownloadBackup("ok.bak");
            fileRes.Should().BeOfType<PhysicalFileResult>();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }

        // Upload null file
        (await controller.UploadBackup(null)).Should().BeOfType<BadRequestObjectResult>();

        // Upload success & failure
        var bytes = Encoding.UTF8.GetBytes("data");
        var formFile = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "test.bak");
        mediator.Setup(m => m.Send(It.IsAny<UploadBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = true, Message = "OK" });
        (await controller.UploadBackup(formFile)).Should().BeOfType<OkObjectResult>();

        var formFile2 = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "bad.bak");
        mediator.Setup(m => m.Send(It.IsAny<UploadBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = false, Message = "Invalid" });
        (await controller.UploadBackup(formFile2)).Should().BeOfType<BadRequestObjectResult>();
    }

    #endregion

    #region ConsolidationController

    [Fact]
    public async Task ConsolidationController_GetStatusAndRetries_Work()
    {
        var mediator = new Mock<IMediator>();
        var logger = new Mock<ILogger<ConsolidationController>>();
        var controller = new ConsolidationController(mediator.Object, logger.Object)
        {
            ControllerContext = CreateControllerContext()
        };

        var statusDto = new ConsolidationStatusDto(
            new ConsolidationHealth(0, 0, 0, null, 0, Array.Empty<AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate.AttendanceConsolidationRequest>()),
            new OutboxHealth(0, 0, 0, null, Array.Empty<OutboxFailure>()),
            null,
            null);
        mediator.Setup(m => m.Send(It.IsAny<GetConsolidationStatusQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(statusDto);
        var statusRes = await controller.GetStatus(999);
        statusRes.Result.Should().BeOfType<OkObjectResult>();

        mediator.Setup(m => m.Send(It.IsAny<RetryFailedConsolidationsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(3));
        (await controller.RetryFailedRequests(Guid.NewGuid())).Should().BeOfType<OkObjectResult>();

        mediator.Setup(m => m.Send(It.IsAny<RetryDeadLetteredEventsCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(2));
        (await controller.RetryDeadLetteredEvents(null)).Should().BeOfType<OkObjectResult>();
    }

    #endregion

    #region ConfigurationController

    [Fact]
    public async Task ConfigurationController_ReloadJobs_CoversAuthAndErrorPaths()
    {
        var repo = new Mock<ISystemConfigurationRepository>();
        var scheduler = new Mock<IAttendanceJobScheduler>();
        var synchronizer = new ScheduledJobsSynchronizer(repo.Object, scheduler.Object);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ApiKey"] = "secret-key" })
            .Build();
        var logger = new Mock<ILogger<ConfigurationController>>();

        var controller = new ConfigurationController(repo.Object, synchronizer, config, logger.Object);

        // Unauthorized
        controller.ControllerContext = CreateControllerContext(role: null, apiKeyHeader: "wrong");
        (await controller.ReloadJobs()).Should().BeOfType<UnauthorizedObjectResult>();

        // Authorized via API key, config null -> NotFound
        controller.ControllerContext = CreateControllerContext(role: null, apiKeyHeader: "secret-key");
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((SystemConfiguration?)null);
        (await controller.ReloadJobs()).Should().BeOfType<NotFoundObjectResult>();

        // Authorized via Admin role, config present -> Ok
        controller.ControllerContext = CreateControllerContext(role: "Administrador");
        var sysConfig = SystemConfiguration.CreateDefault();
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(sysConfig);
        (await controller.ReloadJobs()).Should().BeOfType<OkObjectResult>();

        // Exception -> 500
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB down"));
        var err = await controller.ReloadJobs();
        err.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(500);
    }

    #endregion

    #region ExternalLogsController

    [Fact]
    public async Task ExternalLogsController_ReceiveLog_CoversAuthExternalBranchAndStandardPaths()
    {
        var sender = new Mock<ISender>();
        var extRepo = new Mock<IExternalAttendanceLogRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var uow = new Mock<IUnitOfWork>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ExternalLogs:ApiKey"] = "ext-key" })
            .Build();
        var normalizer = new Mock<ITimeNormalizer>();
        normalizer.Setup(n => n.ToUtc(It.IsAny<DateTime>(), It.IsAny<string?>()))
            .Returns((DateTime d, string? _) => DateTime.SpecifyKind(d, DateTimeKind.Utc));
        var logger = new Mock<ILogger<ExternalLogsController>>();

        var controller = new ExternalLogsController(
            sender.Object, extRepo.Object, branchRepo.Object, uow.Object, config, normalizer.Object, logger.Object);

        var req = new ExternalLogRequest
        {
            EmployeeId = "101",
            BranchCode = "E01",
            CheckTime = new DateTime(2026, 3, 10, 8, 0, 0),
            VerifyMethod = 1,
            CheckType = 0,
            SourceDevice = "DEV1"
        };

        // Unauthorized
        controller.ControllerContext = CreateControllerContext(role: null);
        (await controller.ReceiveLog(req)).Should().BeOfType<UnauthorizedObjectResult>();

        // Authorized via x-api-key, external branch duplicate
        controller.ControllerContext = CreateControllerContext(role: null, apiKeyHeader: "ext-key");
        var extBranch = Branch.Create("E01", "Sucursal Ext", "Addr", isExternal: true);
        branchRepo.Setup(b => b.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extBranch });
        extRepo.Setup(e => e.ExcludeAlreadyStoredAsync(It.IsAny<IReadOnlyList<ExternalAttendanceLog>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ExternalAttendanceLog>());
        (await controller.ReceiveLog(req)).Should().BeOfType<OkObjectResult>();

        // External branch new log
        extRepo.Setup(e => e.ExcludeAlreadyStoredAsync(It.IsAny<IReadOnlyList<ExternalAttendanceLog>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ExternalAttendanceLog> logs, CancellationToken _) => logs);
        (await controller.ReceiveLog(req)).Should().BeOfType<OkObjectResult>();
        extRepo.Verify(e => e.AddAsync(It.IsAny<ExternalAttendanceLog>(), It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Standard punch success
        controller.ControllerContext = CreateControllerContext(role: "Administrador");
        var stdReq = new ExternalLogRequest { EmployeeId = "102", CheckTime = new DateTime(2026, 3, 10, 9, 0, 0) };
        sender.Setup(s => s.Send(It.IsAny<RecordAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        (await controller.ReceiveLog(stdReq)).Should().BeOfType<OkObjectResult>();

        // Standard punch failure
        sender.Setup(s => s.Send(It.IsAny<RecordAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Failure("invalid"));
        (await controller.ReceiveLog(stdReq)).Should().BeOfType<BadRequestObjectResult>();
    }

    #endregion
}
