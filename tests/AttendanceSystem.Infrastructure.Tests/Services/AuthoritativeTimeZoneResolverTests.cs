using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class AuthoritativeTimeZoneResolverTests
{
    private readonly Mock<IDeviceRepository> _deviceRepo = new();
    private readonly Mock<IBranchRepository> _branchRepo = new();
    private readonly Mock<IEmployeeRepository> _employeeRepo = new();
    private readonly Mock<ISystemConfigurationRepository> _configRepo = new();

    private AuthoritativeTimeZoneResolver CreateSut() => new(
        _deviceRepo.Object,
        _branchRepo.Object,
        _employeeRepo.Object,
        _configRepo.Object,
        NullLogger<AuthoritativeTimeZoneResolver>.Instance);

    private void SetupSystemTimeZone(string tz)
    {
        var cfg = SystemConfiguration.CreateDefault();
        cfg.UpdateDefaultTimeZone(tz);
        _configRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
    }

    [Fact]
    public async Task ResolveForDeviceAsync_ReturnsDeviceTimeZone_OrFallsBackOnNullOrException()
    {
        SetupSystemTimeZone("America/Monterrey");
        var sut = CreateSut();
        var devId = DeviceId.From("DEV1");
        var device = Device.Create(devId.Value, "Clock", "10.0.0.1", 4370, DeviceBrand.ZKTeco, "Main", timeZoneId: "America/Tijuana");

        _deviceRepo.Setup(r => r.GetByIdAsync(devId, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        (await sut.ResolveForDeviceAsync(devId)).Should().Be("America/Tijuana");

        // Null deviceId -> system default
        (await sut.ResolveForDeviceAsync(null)).Should().Be("America/Monterrey");

        // Repo throws -> falls back to system default
        _deviceRepo.Setup(r => r.GetByIdAsync(devId, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));
        (await sut.ResolveForDeviceAsync(devId)).Should().Be("America/Monterrey");
    }

    [Fact]
    public async Task ResolveForBranchAsync_ReturnsBranchTimeZone_OrFallsBackOnNullOrException()
    {
        SetupSystemTimeZone("America/Cancun");
        var sut = CreateSut();
        var branch = Branch.Create("M01", "Matriz", null, timeZoneId: "America/Chihuahua");

        _branchRepo.Setup(r => r.GetByIdAsync(branch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        (await sut.ResolveForBranchAsync(branch.Id)).Should().Be("America/Chihuahua");

        (await sut.ResolveForBranchAsync(null)).Should().Be("America/Cancun");

        _branchRepo.Setup(r => r.GetByIdAsync(branch.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("err"));
        (await sut.ResolveForBranchAsync(branch.Id)).Should().Be("America/Cancun");
    }

    [Fact]
    public async Task ResolveForEmployeeAsync_ReturnsBranchTimeZone_OrFallsBackOnNullOrException()
    {
        SetupSystemTimeZone("America/Merida");
        var sut = CreateSut();
        var branch = Branch.Create("S01", "Suc", null, timeZoneId: "America/Hermosillo");
        var empId = EmployeeId.From("100");
        var emp = Employee.Create(empId, "Juan", "Perez", "j@p.com", null, DateTime.Today, Gender.Male,
            branch.Id, DepartmentId.From(Guid.NewGuid()), PositionId.From(Guid.NewGuid()), ShiftType.Matutino);

        _employeeRepo.Setup(r => r.GetByIdAsync(empId, It.IsAny<CancellationToken>())).ReturnsAsync(emp);
        _branchRepo.Setup(r => r.GetByIdAsync(branch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(branch);

        (await sut.ResolveForEmployeeAsync(empId)).Should().Be("America/Hermosillo");
        (await sut.ResolveForEmployeeAsync(null)).Should().Be("America/Merida");

        _employeeRepo.Setup(r => r.GetByIdAsync(empId, It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
        (await sut.ResolveForEmployeeAsync(empId)).Should().Be("America/Merida");
    }

    [Fact]
    public async Task GetSystemDefaultTimeZoneAsync_FallsBackToGlobalDefaultOnNullOrException()
    {
        var sut = CreateSut();

        _configRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync((SystemConfiguration?)null);
        (await sut.GetSystemDefaultTimeZoneAsync()).Should().Be("America/Mexico_City");

        _configRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("db error"));
        (await sut.GetSystemDefaultTimeZoneAsync()).Should().Be("America/Mexico_City");
    }
}
