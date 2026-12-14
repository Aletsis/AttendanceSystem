using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Devices.Commands.ClearDeviceLogs;
using AttendanceSystem.Application.Features.Devices.Commands.DeleteDeviceUser;
using AttendanceSystem.Application.Features.Devices.Commands.DeleteDeviceUserFingerprints;
using AttendanceSystem.Application.Features.Devices.Commands.ImportUsersFromDevice;
using AttendanceSystem.Application.Features.Devices.Commands.QueryDeviceOptions;
using AttendanceSystem.Application.Features.Devices.Commands.RefreshDeviceInfo;
using AttendanceSystem.Application.Features.Devices.Commands.ResetDeviceToFactory;
using AttendanceSystem.Application.Features.Devices.Queries;
using AttendanceSystem.Application.Features.Devices.Queries.GetActiveDevices;
using AttendanceSystem.Application.Features.Devices.Queries.GetDeviceUsers;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Devices;

public class DeviceHandlersTests
{
    private static DeviceDto MakeDeviceDto(string id = "DEV-1", DeviceDownloadMethod method = DeviceDownloadMethod.Sdk, string? serial = "SN123") =>
        new(id, "Reloj 1", "192.168.1.10", 4370, "Entrada", true, "Online", DeviceBrand.ZKTeco, method,
            null, 0, false, serial, "1.0", "ZMM", 10, 10, 0, 100, 1000, 1000, 0, 50000);

    [Fact]
    public async Task ImportUsersFromDevice_CoversNotFoundConnFailInternalExternalSkippedAndException()
    {
        var clientFactory = new Mock<IDeviceClientFactory>();
        var client = new Mock<IDeviceClient>();
        var deviceRepo = new Mock<IDeviceRepository>();
        var empRepo = new Mock<IEmployeeRepository>();
        var extRepo = new Mock<IExternalEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var uow = new Mock<IUnitOfWork>();

        var handler = new ImportUsersFromDeviceCommandHandler(
            clientFactory.Object, deviceRepo.Object, empRepo.Object, extRepo.Object,
            branchRepo.Object, uow.Object, NullLogger<ImportUsersFromDeviceCommandHandler>.Instance);

        var device = Device.Create("DEV-1", "Reloj 1", "10.0.0.1", 4370);
        clientFactory.Setup(f => f.GetClient(device)).Returns(client.Object);

        // 1. Not found
        deviceRepo.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Device?)null);
        (await handler.Handle(new ImportUsersFromDeviceCommand("DEV-1"), CancellationToken.None))
            .Error.Should().Contain("no encontrado");

        // 2. Connection failed
        deviceRepo.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        client.Setup(c => c.ConnectAsync(device.IpAddress, device.Port, device.Username, device.Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        (await handler.Handle(new ImportUsersFromDeviceCommand("DEV-1"), CancellationToken.None))
            .Error.Should().Contain("No se pudo conectar");

        // 3. Success with internal employee, external employee, blank id, duplicate id, and unknown id
        client.Setup(c => c.ConnectAsync(device.IpAddress, device.Port, device.Username, device.Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var extBranch = Branch.Create("E01", "Externa 1", null, isExternal: true);
        var emp = Employee.Create(EmployeeId.From("100"), "Ana", "Lopez", "a@t.com", null,
            new DateTime(2024, 1, 1), Gender.Female, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(), ShiftType.Matutino, null);
        var extEmp = ExternalEmployee.Create(extBranch.Id, "50", "Pedro", "Ext");

        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { emp });
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { extBranch });
        extRepo.Setup(r => r.GetByBranchAndEmployeeNumberAsync(extBranch.Id, "50", It.IsAny<CancellationToken>())).ReturnsAsync(extEmp);

        var deviceUsers = new List<DeviceUserDto>
        {
            new("", "Blank", "", 0, true),
            new("100", "Ana", "pass", 0, true, "CARD1", new List<DeviceFingerprintDto> { new(0, "TPL1") }, "FACE1", "PHOTO1"),
            new("100", "Ana Dup", "pass", 0, true),
            new("E0150", "Pedro", "", 0, true, "CARD-EXT", new List<DeviceFingerprintDto> { new(1, "TPL-EXT") }),
            new("9999", "Unknown", "", 0, true)
        };
        client.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(deviceUsers);

        var ok = await handler.Handle(new ImportUsersFromDeviceCommand("DEV-1"), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.Should().Be(2);
        empRepo.Verify(r => r.Update(emp), Times.Once);
        extRepo.Verify(r => r.Update(extEmp), Times.Once);
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        client.Verify(c => c.DisconnectAsync(It.IsAny<CancellationToken>()), Times.Once);

        // 4. Exception
        client.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("sdk boom"));
        var err = await handler.Handle(new ImportUsersFromDeviceCommand("DEV-1"), CancellationToken.None);
        err.IsFailure.Should().BeTrue();
        err.Error.Should().Contain("sdk boom");
    }

    [Fact]
    public async Task RefreshDeviceInfo_NotFoundConnFailNullInfoAndSuccess()
    {
        var deviceRepo = new Mock<IDeviceRepository>();
        var clientFactory = new Mock<IDeviceClientFactory>();
        var client = new Mock<IDeviceClient>();
        var uow = new Mock<IUnitOfWork>();

        var handler = new RefreshDeviceInfoCommandHandler(deviceRepo.Object, clientFactory.Object, uow.Object);
        var guid = Guid.NewGuid();
        var device = Device.Create(guid.ToString(), "Reloj 1", "10.0.0.2", 4370);
        clientFactory.Setup(f => f.GetClient(device)).Returns(client.Object);

        deviceRepo.Setup(r => r.GetByIdAsync(DeviceId.From(guid.ToString()), It.IsAny<CancellationToken>())).ReturnsAsync((Device?)null);
        (await handler.Handle(new RefreshDeviceInfoCommand(guid), CancellationToken.None)).Error.Should().Contain("no encontrado");

        deviceRepo.Setup(r => r.GetByIdAsync(DeviceId.From(guid.ToString()), It.IsAny<CancellationToken>())).ReturnsAsync(device);
        client.Setup(c => c.ConnectAsync(device.IpAddress, device.Port, device.Username, device.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new RefreshDeviceInfoCommand(guid), CancellationToken.None)).Error.Should().Contain("No se pudo conectar");

        client.Setup(c => c.ConnectAsync(device.IpAddress, device.Port, device.Username, device.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        client.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DeviceInfoDto?)null);
        (await handler.Handle(new RefreshDeviceInfoCommand(guid), CancellationToken.None)).Error.Should().Contain("No se pudo obtener");

        var info = new DeviceInfoDto("SN99", "Reloj 1", "FW2", "ZMM", 10, 20, 5, 300, 1000, 2000, 500, 50000, "2.4", "6.3", "AA:BB:CC");
        client.Setup(c => c.GetDeviceInfoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(info);
        var ok = await handler.Handle(new RefreshDeviceInfoCommand(guid), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        device.HardwareInfo.SerialNumber.Should().Be("SN99");
        deviceRepo.Verify(r => r.UpdateAsync(device, It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        client.Verify(c => c.DisconnectAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task GetActiveDevices_MapsAllDeviceFields()
    {
        var repo = new Mock<IDeviceRepository>();
        var device = Device.Create("DEV-A", "Reloj A", "10.0.0.9", 4370, DeviceBrand.ZKTeco, "Recepción", false, DeviceDownloadMethod.Adms, timeZoneId: "UTC");
        repo.Setup(r => r.GetActiveDevicesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { device });

        var handler = new GetActiveDevicesQueryHandler(repo.Object);
        var res = await handler.Handle(new GetActiveDevicesQuery(), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        var dto = res.Value.Single();
        dto.DeviceId.Should().Be("DEV-A");
        dto.Name.Should().Be("Reloj A");
        dto.IpAddress.Should().Be("10.0.0.9");
        dto.TimeZoneId.Should().Be("UTC");
    }

    [Fact]
    public async Task ResetDeviceToFactory_AllBranches()
    {
        var factory = new Mock<IDeviceClientFactory>();
        var queries = new Mock<IDeviceQueries>();
        var client = new Mock<IDeviceClient>();
        var handler = new ResetDeviceToFactoryHandler(factory.Object, queries.Object);
        var dto = MakeDeviceDto();
        factory.Setup(f => f.GetClient(dto)).Returns(client.Object);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new ResetDeviceToFactoryCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("NotFound");

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(dto);
        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new ResetDeviceToFactoryCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("ConnectionFailed");

        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        client.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new ResetDeviceToFactoryCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("ResetFailed");

        client.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new ResetDeviceToFactoryCommand("DEV-1"), CancellationToken.None)).IsSuccess.Should().BeTrue();

        client.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
        (await handler.Handle(new ResetDeviceToFactoryCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("boom");
    }

    [Fact]
    public async Task DeleteDeviceUserFingerprints_AllBranches()
    {
        var factory = new Mock<IDeviceClientFactory>();
        var queries = new Mock<IDeviceQueries>();
        var client = new Mock<IDeviceClient>();
        var handler = new DeleteDeviceUserFingerprintsHandler(factory.Object, queries.Object);
        var dto = MakeDeviceDto();
        factory.Setup(f => f.GetClient(dto)).Returns(client.Object);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new DeleteDeviceUserFingerprintsCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("NotFound");

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(dto);
        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeleteDeviceUserFingerprintsCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("ConnectionFailed");

        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        client.Setup(c => c.DeleteUserFingerprintsAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeleteDeviceUserFingerprintsCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("DeleteFingerprintsFailed");

        client.Setup(c => c.DeleteUserFingerprintsAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new DeleteDeviceUserFingerprintsCommand("DEV-1", "10"), CancellationToken.None)).IsSuccess.Should().BeTrue();

        client.Setup(c => c.DeleteUserFingerprintsAsync("10", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("fp err"));
        (await handler.Handle(new DeleteDeviceUserFingerprintsCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("fp err");
    }

    [Fact]
    public async Task DeleteDeviceUser_AllBranches()
    {
        var factory = new Mock<IDeviceClientFactory>();
        var queries = new Mock<IDeviceQueries>();
        var client = new Mock<IDeviceClient>();
        var handler = new DeleteDeviceUserHandler(factory.Object, queries.Object);
        var dto = MakeDeviceDto();
        factory.Setup(f => f.GetClient(dto)).Returns(client.Object);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new DeleteDeviceUserCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("NotFound");

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(dto);
        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeleteDeviceUserCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("ConnectionFailed");

        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        client.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new DeleteDeviceUserCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("DeleteUserFailed");

        client.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new DeleteDeviceUserCommand("DEV-1", "10"), CancellationToken.None)).IsSuccess.Should().BeTrue();

        client.Setup(c => c.DeleteUserAsync("10", It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("del err"));
        (await handler.Handle(new DeleteDeviceUserCommand("DEV-1", "10"), CancellationToken.None)).Error.Should().Contain("del err");
    }

    [Fact]
    public async Task ClearDeviceLogs_AllBranches()
    {
        var factory = new Mock<IDeviceClientFactory>();
        var queries = new Mock<IDeviceQueries>();
        var client = new Mock<IDeviceClient>();
        var handler = new ClearDeviceLogsHandler(factory.Object, queries.Object);
        var dto = MakeDeviceDto();
        factory.Setup(f => f.GetClient(dto)).Returns(client.Object);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new ClearDeviceLogsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("NotFound");

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(dto);
        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new ClearDeviceLogsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("ConnectionFailed");

        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        client.Setup(c => c.ClearLogsAsync("DEV-1", null, null, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new ClearDeviceLogsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("ClearLogsFailed");

        client.Setup(c => c.ClearLogsAsync("DEV-1", null, null, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new ClearDeviceLogsCommand("DEV-1"), CancellationToken.None)).IsSuccess.Should().BeTrue();

        client.Setup(c => c.ClearLogsAsync("DEV-1", null, null, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("clr err"));
        (await handler.Handle(new ClearDeviceLogsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("clr err");
    }

    [Fact]
    public async Task QueryDeviceOptions_AllBranches()
    {
        var queries = new Mock<IDeviceQueries>();
        var adms = new Mock<IAdmsCommandService>();
        var handler = new QueryDeviceOptionsHandler(queries.Object, adms.Object, NullLogger<QueryDeviceOptionsHandler>.Instance);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new QueryDeviceOptionsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("no encontrado");

        // SDK device rejected
        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(MakeDeviceDto("DEV-1", DeviceDownloadMethod.Sdk, "SN1"));
        (await handler.Handle(new QueryDeviceOptionsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("ADMS");

        // ADMS without serial rejected
        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(MakeDeviceDto("DEV-1", DeviceDownloadMethod.Adms, " "));
        (await handler.Handle(new QueryDeviceOptionsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("número de serie");

        // ADMS with serial succeeds
        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(MakeDeviceDto("DEV-1", DeviceDownloadMethod.Adms, "SN-ADMS"));
        (await handler.Handle(new QueryDeviceOptionsCommand("DEV-1"), CancellationToken.None)).IsSuccess.Should().BeTrue();
        adms.Verify(a => a.EnqueueCommandAsync("SN-ADMS", "INFO", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);

        // Exception
        adms.Setup(a => a.EnqueueCommandAsync("SN-ADMS", "INFO", It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("queue err"));
        (await handler.Handle(new QueryDeviceOptionsCommand("DEV-1"), CancellationToken.None)).Error.Should().Contain("queue err");
    }

    [Fact]
    public async Task GetDeviceUsers_AllBranches()
    {
        var factory = new Mock<IDeviceClientFactory>();
        var queries = new Mock<IDeviceQueries>();
        var client = new Mock<IDeviceClient>();
        var handler = new GetDeviceUsersHandler(factory.Object, queries.Object);
        var dto = MakeDeviceDto();
        factory.Setup(f => f.GetClient(dto)).Returns(client.Object);

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync((DeviceDto?)null);
        (await handler.Handle(new GetDeviceUsersQuery("DEV-1"), CancellationToken.None)).Error.Should().Contain("NotFound");

        queries.Setup(q => q.GetDeviceByIdAsync("DEV-1", It.IsAny<CancellationToken>())).ReturnsAsync(dto);
        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new GetDeviceUsersQuery("DEV-1"), CancellationToken.None)).Error.Should().Contain("ConnectionFailed");

        client.Setup(c => c.ConnectAsync(dto.IpAddress, dto.Port, dto.Username, dto.Password, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var users = new List<DeviceUserDto> { new("1", "Ana", "", 0, true) };
        client.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(users);
        var ok = await handler.Handle(new GetDeviceUsersQuery("DEV-1"), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.Should().HaveCount(1);

        client.Setup(c => c.GetAllUsersAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("users err"));
        (await handler.Handle(new GetDeviceUsersQuery("DEV-1"), CancellationToken.None)).Error.Should().Contain("users err");
    }
}
