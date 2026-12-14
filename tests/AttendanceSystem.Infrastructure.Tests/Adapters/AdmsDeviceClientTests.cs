using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Infrastructure.Adapters;
using AttendanceSystem.ZKTeco.Grpc;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Infrastructure.Tests.Adapters;

public class AdmsDeviceClientTests
{
    private const string Serial = "CKUH204160111";
    private static AsyncUnaryCall<T> Reply<T>(T value) => new(Task.FromResult(value),
        Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Info_TriesSdkFirst_AndOnlyRequestsInfoWhenSdkUnavailable(bool sdkAvailable, bool infoAvailable)
    {
        var calls = new List<string>();
        var grpc = new Mock<ZKTecoService.ZKTecoServiceClient>(MockBehavior.Strict);
        grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("sdk-connect"))
            .Returns(() => Reply(new ConnectDeviceResponse { Success = sdkAvailable }));
        grpc.Setup(c => c.GetDeviceInfoAsync(It.IsAny<GetDeviceInfoRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("sdk-info"))
            .Returns(() => Reply(new GetDeviceInfoResponse
            {
                Success = infoAvailable,
                DeviceInfo = new DeviceInfo { SerialNumber = Serial, FirmwareVersion = "1.0" }
            }));
        grpc.Setup(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new DisconnectDeviceResponse { Success = true }));

        var commands = new Mock<IAdmsCommandService>(MockBehavior.Strict);
        var infoCommand = Guid.NewGuid();
        var expected = new DeviceInfoDto(Serial, "MiniAC Plus", "1.0", "ZKTeco", 1, 0, 1, 0, 100, 100, 100, 100);
        // La respuesta se espera sobre el comando encolado (su fila), así que primero se encola y luego se espera.
        commands.Setup(s => s.EnqueueCommandAsync(Serial, "INFO", null, It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("INFO"))
            .ReturnsAsync(infoCommand);
        commands.Setup(s => s.WaitForDeviceInfoAsync(infoCommand, TimeSpan.FromSeconds(30), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("wait"))
            .ReturnsAsync(expected);

        using var provider = new ServiceCollection()
            .AddSingleton(new GrpcZKTecoDeviceClient(grpc.Object, NullLogger<GrpcZKTecoDeviceClient>.Instance))
            .BuildServiceProvider();
        var client = new AdmsDeviceClient(commands.Object, provider, NullLogger<AdmsDeviceClient>.Instance);
        client.SetDevice(Serial, "acc");
        await client.ConnectAsync("192.0.2.1", 4370);

        var result = await client.GetDeviceInfoAsync();

        result!.SerialNumber.Should().Be(Serial);
        calls.Should().Equal(infoAvailable ? new[] { "sdk-connect", "sdk-info" } :
            sdkAvailable ? new[] { "sdk-connect", "sdk-info", "INFO", "wait" } : new[] { "sdk-connect", "INFO", "wait" });
        commands.Verify(s => s.EnqueueCommandAsync(Serial, "INFO", null, It.IsAny<CancellationToken>()), infoAvailable ? Times.Never() : Times.Once());
        grpc.Verify(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), Times.Once());
        grpc.Verify(c => c.GetDeviceInfoAsync(It.IsAny<GetDeviceInfoRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), sdkAvailable ? Times.Once() : Times.Never());
        grpc.Verify(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), sdkAvailable ? Times.Once() : Times.Never());
        grpc.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Info_WhenAlreadyCancelled_DoesNotContactSdkOrEnqueueCommands()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var commands = new Mock<IAdmsCommandService>(MockBehavior.Strict);
        var client = new AdmsDeviceClient(commands.Object, provider, NullLogger<AdmsDeviceClient>.Instance);
        client.SetDevice(Serial, "acc");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetDeviceInfoAsync(cancellation.Token));
        commands.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SetUser_ForManyUsers_ConnectsBySdkOnce_UntilDisconnect(bool sdkAvailable)
    {
        var grpc = new Mock<ZKTecoService.ZKTecoServiceClient>();
        grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new ConnectDeviceResponse { Success = sdkAvailable }));
        grpc.Setup(c => c.RegisterEmployeeAsync(It.IsAny<RegisterEmployeeRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new RegisterEmployeeResponse { Success = true }));
        grpc.Setup(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(),
                It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => Reply(new DisconnectDeviceResponse { Success = true }));
        var commands = new Mock<IAdmsCommandService>();

        using var provider = new ServiceCollection()
            .AddTransient(_ => new GrpcZKTecoDeviceClient(grpc.Object, NullLogger<GrpcZKTecoDeviceClient>.Instance))
            .BuildServiceProvider();
        var client = new AdmsDeviceClient(commands.Object, provider, NullLogger<AdmsDeviceClient>.Instance);
        client.SetDevice(Serial, "acc");
        await client.ConnectAsync("192.0.2.1", 4370);

        foreach (var id in new[] { "1", "2", "3" })
            (await client.SetUserAsync(new DeviceUserDto(id, "E", "", 0, true))).Should().BeTrue();
        await client.DisconnectAsync();

        grpc.Verify(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), Times.Once(), "sin SDK no se espera su timeout por cada usuario");
        grpc.Verify(c => c.RegisterEmployeeAsync(It.IsAny<RegisterEmployeeRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), sdkAvailable ? Times.Exactly(3) : Times.Never());
        grpc.Verify(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), sdkAvailable ? Times.Once() : Times.Never());
        commands.Verify(s => s.EnqueueCommandAsync(Serial, It.Is<string>(c => c.StartsWith("DATA UPDATE user")), null, It.IsAny<CancellationToken>()),
            sdkAvailable ? Times.Never() : Times.Exactly(3));
    }

    [Fact]
    public async Task SetUser_ByAdms_SendsTheNameCleanedLikeTheSdk()
    {
        var commands = new Mock<IAdmsCommandService>();
        var client = new AdmsDeviceClient(commands.Object, new ServiceCollection().BuildServiceProvider(), NullLogger<AdmsDeviceClient>.Instance);
        client.SetDevice(Serial, "acc");

        var sent = await client.SetUserAsync(new DeviceUserDto("B01123", "Carlos Eduardo Santana Gómez", "", 0, true));

        sent.Should().BeTrue();
        commands.Verify(s => s.EnqueueCommandAsync(Serial,
            It.Is<string>(c => c.StartsWith("DATA UPDATE user\tPIN=B01123\tName=Carlos Eduardo Santana G\tPri=")), null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("att")]
    [InlineData(null)]
    public async Task SetUser_ByAdms_OnAttendanceDevice_UsesAttendancePushTables(string? deviceType)
    {
        // SenseFace M2F (pushver 2.4.1, DeviceType=att) rechaza "DATA UPDATE user" con -1004.
        const string attSerial = "UFS2252602469";
        var sentCommands = new List<string>();
        var commands = new Mock<IAdmsCommandService>();
        commands.Setup(s => s.EnqueueCommandAsync(attSerial, It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .Callback<string, string, Guid?, CancellationToken>((_, c, _, _) => sentCommands.Add(c))
            .ReturnsAsync(Guid.NewGuid());
        var client = new AdmsDeviceClient(commands.Object, new ServiceCollection().BuildServiceProvider(), NullLogger<AdmsDeviceClient>.Instance);
        client.SetDevice(attSerial, deviceType);

        var sent = await client.SetUserAsync(new DeviceUserDto("978", "Ana", "", 0, true,
            Fingerprints: new List<DeviceFingerprintDto> { new(6, "TS9TUzIx") }));
        await client.DeleteUserAsync("978");

        sent.Should().BeTrue();
        sentCommands.Should().Equal(
            "DATA UPDATE USERINFO PIN=978\tName=Ana\tPri=0",
            "DATA UPDATE FINGERTMP PIN=978\tFID=6\tSize=8\tValid=1\tTMP=TS9TUzIx",
            "DATA DELETE USERINFO PIN=978");
    }
}
