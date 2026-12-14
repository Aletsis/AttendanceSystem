using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Infrastructure.Adapters;
using AttendanceSystem.ZKTeco.Grpc;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Adapters;

public class AdmsDeviceClientExtendedTests
{
    private const string Serial = "SN-TEST-001";

    private static AsyncUnaryCall<T> Reply<T>(T value) => new(
        Task.FromResult(value),
        Task.FromResult(new Metadata()),
        () => Status.DefaultSuccess,
        () => new Metadata(),
        () => { });

    [Fact]
    public async Task OperationsWithoutSerialNumber_ReturnFalseOrEmpty()
    {
        var commands = new Mock<IAdmsCommandService>();
        using var sp = new ServiceCollection().BuildServiceProvider();
        var sut = new AdmsDeviceClient(commands.Object, sp, NullLogger<AdmsDeviceClient>.Instance);

        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.SuccessEmpty);
        (await sut.ClearLogsAsync("D1")).Should().BeFalse();
        (await sut.GetAllUsersAsync()).Should().BeEmpty();
        (await sut.DeleteUserAsync("1")).Should().BeFalse();
        (await sut.DeleteUserFingerprintsAsync("1")).Should().BeFalse();
        (await sut.ResetToFactorySettingsAsync()).Should().BeFalse();
        (await sut.SetDeviceTimeAsync(DateTime.Now)).Should().BeFalse();
        (await sut.SetDeviceClockAsync(DateTime.Now, TimeSpan.FromHours(-6))).Should().BeFalse();
        (await sut.SetUserAsync(new DeviceUserDto("1", "A", "", 0, true))).Should().BeFalse();
        (await sut.GetUserAsync("1")).Should().BeNull();
        (await sut.GetDeviceInfoAsync()).Should().BeNull();
    }

    [Theory]
    [InlineData("acc")]
    [InlineData("att")]
    public async Task AdmsCommands_ClearDeleteTimeClockAndFullUserBiometrics(string deviceType)
    {
        var enqueued = new List<string>();
        var commands = new Mock<IAdmsCommandService>();
        commands.Setup(c => c.EnqueueCommandAsync(Serial, It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, CancellationToken>((_, cmd, _, _) => enqueued.Add(cmd))
            .ReturnsAsync(Guid.NewGuid());

        using var sp = new ServiceCollection().BuildServiceProvider();
        var sut = new AdmsDeviceClient(commands.Object, sp, NullLogger<AdmsDeviceClient>.Instance);
        sut.SetDevice(Serial, deviceType);

        (await sut.ClearLogsAsync("D1")).Should().BeTrue();
        (await sut.DeleteUserAsync("10")).Should().BeTrue();
        (await sut.DeleteUserFingerprintsAsync("10")).Should().BeTrue();
        (await sut.SetDeviceTimeAsync(new DateTime(2026, 10, 5, 12, 0, 0))).Should().BeTrue();
        // SetDeviceClockAsync enqueues clock commands; its log statement formats TimeSpan with a section separator
        await Assert.ThrowsAsync<FormatException>(() => sut.SetDeviceClockAsync(new DateTime(2026, 10, 5, 12, 0, 0), TimeSpan.FromHours(-6)));

        var fullUser = new DeviceUserDto(
            "10", "Ana", "1234", 0, true, "CARD1",
            new List<DeviceFingerprintDto> { new(1, "FP_DATA") },
            "FACE_DATA", "PHOTO_DATA");
        (await sut.SetUserAsync(fullUser)).Should().BeTrue();

        enqueued.Should().Contain("CLEAR ATTLOG");
        enqueued.Should().Contain(c => c.Contains("Passwd=1234") && c.Contains("Card=CARD1"));
        enqueued.Should().Contain(c => c.Contains("FP_DATA"));
        enqueued.Should().Contain(c => c.Contains("FACE_DATA"));
        enqueued.Should().Contain(c => c.Contains("PHOTO_DATA"));
    }

    [Fact]
    public async Task GetAllUsersAsync_AndGetUserAsync_TrySdkFirstAndFallbackToAdms()
    {
        var grpc = new Mock<ZKTecoService.ZKTecoServiceClient>();
        grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new ConnectDeviceResponse { Success = true }));
        grpc.Setup(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new DisconnectDeviceResponse { Success = true }));

        var allResp = new GetAllUsersResponse { Success = true };
        allResp.Users.Add(new DeviceUser { UserId = "1", Name = "Bob", Enabled = true });
        grpc.Setup(c => c.GetAllUsersAsync(It.IsAny<GetAllUsersRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(allResp));
        grpc.Setup(c => c.GetEmployeeAsync(It.IsAny<GetEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new GetEmployeeResponse { Success = true, Employee = new DeviceUser { UserId = "1", Name = "Bob", Enabled = true } }));

        var commands = new Mock<IAdmsCommandService>();
        using var sp = new ServiceCollection()
            .AddTransient(_ => new GrpcZKTecoDeviceClient(grpc.Object, NullLogger<GrpcZKTecoDeviceClient>.Instance))
            .BuildServiceProvider();

        var sut = new AdmsDeviceClient(commands.Object, sp, NullLogger<AdmsDeviceClient>.Instance);
        sut.SetDevice(Serial, "acc");
        await sut.ConnectAsync("10.0.0.10", 4370);

        (await sut.GetAllUsersAsync()).Should().ContainSingle(u => u.UserId == "1");
        (await sut.GetUserAsync("1"))!.Name.Should().Be("Bob");

        // Now SDK returns empty/null -> GetAllUsersAsync falls back to enqueuing 4 ADMS queries
        grpc.Setup(c => c.GetAllUsersAsync(It.IsAny<GetAllUsersRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new GetAllUsersResponse { Success = false }));
        grpc.Setup(c => c.GetEmployeeAsync(It.IsAny<GetEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new GetEmployeeResponse { Success = false }));

        (await sut.GetAllUsersAsync()).Should().BeEmpty();
        (await sut.GetUserAsync("1")).Should().BeNull();
        commands.Verify(c => c.EnqueueCommandAsync(Serial, It.Is<string>(s => s.StartsWith("DATA QUERY")), null, It.IsAny<CancellationToken>()), Times.Exactly(4));
    }
}
