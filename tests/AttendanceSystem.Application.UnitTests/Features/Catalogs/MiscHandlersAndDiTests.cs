using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DependencyInjection;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Backup.Commands;
using AttendanceSystem.Application.Features.Backup.Queries;
using AttendanceSystem.Application.Features.Departments.Commands.DeleteDepartment;
using AttendanceSystem.Application.Features.DownloadLogs.Queries.GetDownloadLogs;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Positions.Commands.CreatePosition;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.Services;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Catalogs;

public class MiscHandlersAndDiTests
{
    [Fact]
    public async Task UpdateEmployeeDevicePrivilege_NotFoundSuccessAndException()
    {
        var empRepo = new Mock<IEmployeeRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new UpdateEmployeeDevicePrivilegeCommandHandler(empRepo.Object, uow.Object, NullLogger<UpdateEmployeeDevicePrivilegeCommandHandler>.Instance);

        var emp = Employee.Create(EmployeeId.From("E1"), "Ana", "Lopez", "a@t.com", null,
            new DateTime(2024, 1, 1), Gender.Female, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Matutino, null);

        empRepo.Setup(r => r.GetByIdAsync(emp.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        (await handler.Handle(new UpdateEmployeeDevicePrivilegeCommand("E1", DevicePrivilege.Admin), CancellationToken.None))
            .Error.Should().Contain("No existe");

        empRepo.Setup(r => r.GetByIdAsync(emp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(emp);
        (await handler.Handle(new UpdateEmployeeDevicePrivilegeCommand("E1", DevicePrivilege.Admin), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        emp.DevicePrivilege.Should().Be(DevicePrivilege.Admin);

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("err"));
        (await handler.Handle(new UpdateEmployeeDevicePrivilegeCommand("E1", DevicePrivilege.User), CancellationToken.None))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteDepartment_NotFoundInUseSuccessAndException()
    {
        var deptRepo = new Mock<IDepartmentRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new DeleteDepartmentCommandHandler(deptRepo.Object, empRepo.Object, uow.Object);

        var dept = Department.Create("IT", "Tech");

        deptRepo.Setup(r => r.GetByIdAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Department?)null);
        (await handler.Handle(new DeleteDepartmentCommand(dept.Id.Value), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        deptRepo.Setup(r => r.GetByIdAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync(dept);
        empRepo.Setup(r => r.IsDepartmentInUseAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new DeleteDepartmentCommand(dept.Id.Value), CancellationToken.None))
            .Error.Should().Contain("empleados asignados");

        empRepo.Setup(r => r.IsDepartmentInUseAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeleteDepartmentCommand(dept.Id.Value), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        deptRepo.Verify(r => r.Delete(dept), Times.Once);

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("del fail"));
        (await handler.Handle(new DeleteDepartmentCommand(dept.Id.Value), CancellationToken.None))
            .Error.Should().Contain("del fail");
    }

    [Fact]
    public async Task CreatePosition_SuccessAndException()
    {
        var posRepo = new Mock<IPositionRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new CreatePositionCommandHandler(posRepo.Object, uow.Object);

        var ok = await handler.Handle(new CreatePositionCommand("Supervisor", "Sup", 18000m, true), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.Should().NotBe(Guid.Empty);
        posRepo.Verify(r => r.AddAsync(It.IsAny<Position>(), It.IsAny<CancellationToken>()), Times.Once);

        // DomainException on empty name -> Failure
        var fail = await handler.Handle(new CreatePositionCommand("", "Sup", 18000m, false), CancellationToken.None);
        fail.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteBackupAndGetBackups_CoverSuccessFalseAndException()
    {
        var backupSvc = new Mock<IBackupService>();
        var delHandler = new DeleteBackupCommandHandler(backupSvc.Object, NullLogger<DeleteBackupCommandHandler>.Instance);

        backupSvc.Setup(s => s.DeleteBackupAsync("a.bak", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await delHandler.Handle(new DeleteBackupCommand("a.bak"), CancellationToken.None)).Should().BeTrue();

        backupSvc.Setup(s => s.DeleteBackupAsync("b.bak", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await delHandler.Handle(new DeleteBackupCommand("b.bak"), CancellationToken.None)).Should().BeFalse();

        backupSvc.Setup(s => s.DeleteBackupAsync("c.bak", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("io"));
        (await delHandler.Handle(new DeleteBackupCommand("c.bak"), CancellationToken.None)).Should().BeFalse();

        var getHandler = new GetBackupsQueryHandler(backupSvc.Object, NullLogger<GetBackupsQueryHandler>.Instance);
        var list = new[] { new BackupDto { FileName = "a.bak", FilePath = "/tmp/a.bak", CreatedAt = DateTime.UtcNow, SizeInBytes = 1024, BackupType = "Full", Description = "Manual" } };
        backupSvc.Setup(s => s.GetAvailableBackupsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(list);
        (await getHandler.Handle(new GetBackupsQuery(), CancellationToken.None)).Should().HaveCount(1);

        backupSvc.Setup(s => s.GetAvailableBackupsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("io"));
        (await getHandler.Handle(new GetBackupsQuery(), CancellationToken.None)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetDownloadLogs_WithAndWithoutDateRange()
    {
        var repo = new Mock<IDownloadLogRepository>();
        var handler = new GetDownloadLogsQueryHandler(repo.Object);

        var from = new DateTime(2026, 6, 1);
        var to = new DateTime(2026, 6, 10);
        repo.Setup(r => r.GetByDateRangeAsync(from, to)).ReturnsAsync(Array.Empty<DownloadLog>());
        repo.Setup(r => r.GetRecentAsync(100)).ReturnsAsync(Array.Empty<DownloadLog>());

        (await handler.Handle(new GetDownloadLogsQuery(from, to), CancellationToken.None)).IsSuccess.Should().BeTrue();
        repo.Verify(r => r.GetByDateRangeAsync(from, to), Times.Once);

        (await handler.Handle(new GetDownloadLogsQuery(null, null), CancellationToken.None)).IsSuccess.Should().BeTrue();
        repo.Verify(r => r.GetRecentAsync(100), Times.Once);
    }

    [Fact]
    public void AddApplicationServices_RegistersExpectedCoreServices()
    {
        var services = new ServiceCollection();
        services.AddApplicationServices();

        services.Should().Contain(sd => sd.ServiceType == typeof(IMediator));
        services.Should().Contain(sd => sd.ServiceType == typeof(IPermissionService));
        services.Should().Contain(sd => sd.ServiceType == typeof(AttendanceDeduplicationService));
        services.Should().Contain(sd => sd.ServiceType == typeof(AttendanceValidationService));
        services.Should().Contain(sd => sd.ServiceType == typeof(IConsolidationRequestTracker));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IPermissionService>().Should().NotBeNull();
    }
}
