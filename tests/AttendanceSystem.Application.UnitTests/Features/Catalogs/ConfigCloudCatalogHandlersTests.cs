using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.Features.CloudSync.Commands.SyncCloudLogs;
using AttendanceSystem.Application.Features.CloudSync.Queries.GetPendingExternalLogs;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Application.Features.Departments.Commands.UpdateDepartment;
using AttendanceSystem.Application.Features.Positions.Commands.DeletePosition;
using AttendanceSystem.Application.Features.Positions.Commands.UpdatePosition;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DepartmentAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.PositionAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Catalogs;

public class ConfigCloudCatalogHandlersTests
{
    [Fact]
    public async Task GetSystemConfiguration_NullReturnsDefaultAndExistingMapsFields()
    {
        var repo = new Mock<ISystemConfigurationRepository>();
        var handler = new GetSystemConfigurationQueryHandler(repo.Object);

        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync((SystemConfiguration?)null);
        var def = await handler.Handle(new GetSystemConfigurationQuery(), CancellationToken.None);
        def.IsSuccess.Should().BeTrue();
        def.Value.CompanyName.Should().NotBeNullOrWhiteSpace();

        var existing = SystemConfiguration.CreateDefault();
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        var ok = await handler.Handle(new GetSystemConfigurationQuery(), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.AdmsPort.Should().Be(existing.AdmsPort);
        ok.Value.DoubleTapMinutes.Should().Be(existing.DoubleTapMinutes);
    }

    [Fact]
    public async Task SyncCloudLogs_CoversUploadFailNoLocalBranchesDownloadFailSuccessAndException()
    {
        var cloudSync = new Mock<ICloudLogSyncService>();
        var transfer = new Mock<ILogTransferService>();
        var branchRepo = new Mock<IBranchRepository>();
        var handler = new SyncCloudLogsCommandHandler(cloudSync.Object, transfer.Object, branchRepo.Object, NullLogger<SyncCloudLogsCommandHandler>.Instance);

        // 1. Upload failure
        transfer.Setup(t => t.RetryPendingTransfersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Failure("net err"));
        (await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None)).Error.Should().Contain("subida");

        // 2. Only external branches -> skips download
        transfer.Setup(t => t.RetryPendingTransfersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Result<int>.Success(3));
        branchRepo.Setup(b => b.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Branch.Create("E01", "Ext", null, isExternal: true) });
        var noLocal = await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None);
        noLocal.IsSuccess.Should().BeTrue();
        noLocal.Value.UploadedLogsCount.Should().Be(3);
        noLocal.Value.DownloadedLogsCount.Should().Be(0);

        // 3. Local branch download failure
        branchRepo.Setup(b => b.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Branch.Create("L01", "Local", null, isExternal: false) });
        cloudSync.Setup(c => c.SyncPendingLogsForBranchesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Failure("down err"));
        (await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None)).Error.Should().Contain("descarga");

        // 4. Full success
        cloudSync.Setup(c => c.SyncPendingLogsForBranchesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(5));
        var ok = await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.UploadedLogsCount.Should().Be(3);
        ok.Value.DownloadedLogsCount.Should().Be(5);

        // 5. Exception
        transfer.Setup(t => t.RetryPendingTransfersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
        (await handler.Handle(new SyncCloudLogsCommand(), CancellationToken.None)).Error.Should().Contain("boom");
    }

    [Fact]
    public async Task GetPendingExternalLogs_MapsAllFields()
    {
        var repo = new Mock<IExternalAttendanceLogRepository>();
        var log = ExternalAttendanceLog.Create("E01", "100", new DateTime(2026, 6, 1, 8, 0, 0), 1, 0, "DEV-1");
        repo.Setup(r => r.GetRecentLogsAsync(25, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { log });

        var handler = new GetPendingExternalLogsQueryHandler(repo.Object);
        var res = await handler.Handle(new GetPendingExternalLogsQuery(25), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Should().ContainSingle();
        res.Value[0].BranchCode.Should().Be("E01");
        res.Value[0].EmployeeId.Should().Be("100");
        res.Value[0].SourceDevice.Should().Be("DEV-1");
    }

    [Fact]
    public async Task UpdateDepartment_NotFoundSuccessWithPositionsAndException()
    {
        var deptRepo = new Mock<IDepartmentRepository>();
        var posRepo = new Mock<IPositionRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new UpdateDepartmentCommandHandler(deptRepo.Object, posRepo.Object, uow.Object);

        var dept = Department.Create("Ops", "Desc");
        var pos = Position.Create("Analista", "Desc", 15000m);

        deptRepo.Setup(r => r.GetByIdAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Department?)null);
        (await handler.Handle(new UpdateDepartmentCommand(dept.Id.Value, "Ops 2", "D2"), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        deptRepo.Setup(r => r.GetByIdAsync(dept.Id, It.IsAny<CancellationToken>())).ReturnsAsync(dept);
        posRepo.Setup(r => r.GetByIdAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pos);

        var missingPosId = Guid.NewGuid();
        var ok = await handler.Handle(new UpdateDepartmentCommand(dept.Id.Value, "Ops 2", "D2", new List<Guid> { pos.Id.Value, missingPosId }), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        dept.Name.Should().Be("Ops 2");
        deptRepo.Verify(r => r.Update(dept), Times.Once);

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("db err"));
        (await handler.Handle(new UpdateDepartmentCommand(dept.Id.Value, "Ops 3", "D3"), CancellationToken.None))
            .Error.Should().Contain("db err");
    }

    [Fact]
    public async Task UpdatePosition_NotFoundSuccessAndException()
    {
        var posRepo = new Mock<IPositionRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new UpdatePositionCommandHandler(posRepo.Object, uow.Object);

        var pos = Position.Create("Operador", "Desc", 10000m);

        posRepo.Setup(r => r.GetByIdAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Position?)null);
        (await handler.Handle(new UpdatePositionCommand(pos.Id.Value, "Op 2", "D2", 12000m, true), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        posRepo.Setup(r => r.GetByIdAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pos);
        (await handler.Handle(new UpdatePositionCommand(pos.Id.Value, "Op 2", "D2", 12000m, true), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        pos.Name.Should().Be("Op 2");
        pos.IsCritical.Should().BeTrue();

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("pos err"));
        (await handler.Handle(new UpdatePositionCommand(pos.Id.Value, "Op 3", "D3", 12000m, false), CancellationToken.None))
            .Error.Should().Contain("pos err");
    }

    [Fact]
    public async Task DeletePosition_NotFoundInUseSuccessAndException()
    {
        var posRepo = new Mock<IPositionRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new DeletePositionCommandHandler(posRepo.Object, empRepo.Object, uow.Object);

        var pos = Position.Create("Operador", "Desc", 10000m);

        posRepo.Setup(r => r.GetByIdAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Position?)null);
        (await handler.Handle(new DeletePositionCommand(pos.Id.Value), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        posRepo.Setup(r => r.GetByIdAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pos);
        empRepo.Setup(r => r.IsPositionInUseAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new DeletePositionCommand(pos.Id.Value), CancellationToken.None))
            .Error.Should().Contain("empleados asignados");

        empRepo.Setup(r => r.IsPositionInUseAsync(pos.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeletePositionCommand(pos.Id.Value), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        posRepo.Verify(r => r.Delete(pos), Times.Once);

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("del err"));
        (await handler.Handle(new DeletePositionCommand(pos.Id.Value), CancellationToken.None))
            .Error.Should().Contain("del err");
    }
}
