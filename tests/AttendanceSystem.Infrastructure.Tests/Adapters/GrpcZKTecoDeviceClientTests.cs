using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Infrastructure.Adapters;
using AttendanceSystem.ZKTeco.Grpc;
using FluentAssertions;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Adapters;

public class GrpcZKTecoDeviceClientTests
{
    private readonly Mock<ZKTecoService.ZKTecoServiceClient> _grpc = new();
    private GrpcZKTecoDeviceClient CreateSut() => new(_grpc.Object, NullLogger<GrpcZKTecoDeviceClient>.Instance);

    private static AsyncUnaryCall<T> Reply<T>(T value) => new(
        Task.FromResult(value),
        Task.FromResult(new Metadata()),
        () => Status.DefaultSuccess,
        () => new Metadata(),
        () => { });

    private static AsyncUnaryCall<T> Fault<T>(Exception ex) => new(
        Task.FromException<T>(ex),
        Task.FromResult(new Metadata()),
        () => new Status(StatusCode.Internal, ex.Message),
        () => new Metadata(),
        () => { });

    [Fact]
    public async Task ConnectAsync_HandlesSuccessFailureRpcExceptionAndGeneralException()
    {
        var sut = CreateSut();

        _grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new ConnectDeviceResponse { Success = true }));
        (await sut.ConnectAsync("10.0.0.1", 4370)).Should().BeTrue();

        _grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new ConnectDeviceResponse { Success = false, Message = "refused" }));
        (await sut.ConnectAsync("10.0.0.1", 4370)).Should().BeFalse();

        _grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<ConnectDeviceResponse>(new RpcException(new Status(StatusCode.Unavailable, "down"))));
        (await sut.ConnectAsync("10.0.0.1", 4370)).Should().BeFalse();

        _grpc.Setup(c => c.ConnectDeviceAsync(It.IsAny<ConnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<ConnectDeviceResponse>(new InvalidOperationException("unexpected")));
        (await sut.ConnectAsync("10.0.0.1", 4370)).Should().BeFalse();
    }

    [Fact]
    public async Task GetAttendanceLogsAsync_HandlesAllStatusesAndExceptions()
    {
        var sut = CreateSut();

        // SuccessWithData
        var withData = new GetAttendanceLogsResponse { Success = true, ReadStatus = (int)DeviceReadStatus.SuccessWithData, TotalCount = 1 };
        withData.Records.Add(new AttendanceRecord { UserId = "10", CheckTime = "2026-10-05T08:00:00", VerifyMode = 1, InOutMode = 0, WorkCode = 0 });
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(withData));
        var r1 = await sut.GetAttendanceLogsAsync("D1", DateTime.Today.AddDays(-1), DateTime.Today);
        r1.Status.Should().Be(DeviceReadStatus.SuccessWithData);
        r1.Records.Should().HaveCount(1);

        // Fallback when ReadStatus == 0 and Success == true, empty records
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetAttendanceLogsResponse { Success = true, ReadStatus = 0 }));
        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.SuccessEmpty);

        // Fallback when ReadStatus == 0 and Success == false -> Failed
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetAttendanceLogsResponse { Success = false, ReadStatus = 0, Message = "fail" }));
        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.Failed);

        // Partial
        var partialResp = new GetAttendanceLogsResponse { Success = true, ReadStatus = (int)DeviceReadStatus.Partial, Message = "partial", TotalCount = 2 };
        partialResp.Records.Add(new AttendanceRecord { UserId = "10", CheckTime = "2026-10-05T08:00:00" });
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(partialResp));
        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.Partial);

        // Cancelled
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetAttendanceLogsResponse>(new OperationCanceledException()));
        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.Cancelled);

        // General exception
        _grpc.Setup(c => c.GetAttendanceLogsAsync(It.IsAny<GetAttendanceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetAttendanceLogsResponse>(new InvalidOperationException("err")));
        (await sut.GetAttendanceLogsAsync("D1", null)).Status.Should().Be(DeviceReadStatus.Failed);
    }

    [Fact]
    public async Task ClearLogsAsync_AndDisconnectAsync_CoverGuardsSuccessAndExceptions()
    {
        var sut = CreateSut();

        // Unbounded clear rejected
        (await sut.ClearLogsAsync("D1", null, null)).Should().BeFalse();

        _grpc.Setup(c => c.ClearDeviceLogsAsync(It.IsAny<ClearDeviceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new ClearDeviceLogsResponse { Success = true }));
        (await sut.ClearLogsAsync("D1", DateTime.Today.AddDays(-7), DateTime.Today)).Should().BeTrue();

        _grpc.Setup(c => c.ClearDeviceLogsAsync(It.IsAny<ClearDeviceLogsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<ClearDeviceLogsResponse>(new Exception("err")));
        (await sut.ClearLogsAsync("D1", DateTime.Today, null)).Should().BeFalse();

        _grpc.Setup(c => c.DisconnectDeviceAsync(It.IsAny<DisconnectDeviceRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<DisconnectDeviceResponse>(new Exception("disconnect err")));
        await sut.DisconnectAsync();
    }

    [Fact]
    public async Task GetDeviceInfo_GetAllUsers_GetUser_SetUser_CoverSuccessFailureAndExceptions()
    {
        var sut = CreateSut();

        // GetDeviceInfoAsync
        _grpc.Setup(c => c.GetDeviceInfoAsync(It.IsAny<GetDeviceInfoRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetDeviceInfoResponse
            {
                Success = true,
                DeviceInfo = new DeviceInfo { SerialNumber = "SN1", DeviceName = "ZK", FirmwareVersion = "1.0", Platform = "ZMM", PushVersion = "2.4", SdkVersion = "6.3", MacAddress = "AA:BB" }
            }));
        var info = await sut.GetDeviceInfoAsync();
        info!.PushVersion.Should().Be("2.4");

        _grpc.Setup(c => c.GetDeviceInfoAsync(It.IsAny<GetDeviceInfoRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetDeviceInfoResponse>(new Exception("err")));
        (await sut.GetDeviceInfoAsync()).Should().BeNull();

        // GetAllUsersAsync
        var usersResp = new GetAllUsersResponse { Success = true };
        var u1 = new DeviceUser { UserId = "1", Name = "Ana", Password = "p", Privilege = 0, Enabled = true, CardNumber = "123", FaceTemplate = "F1", Photo = "P1" };
        u1.Fingerprints.Add(new UserFingerprint { FingerIndex = 1, TemplateData = "T1" });
        usersResp.Users.Add(u1);
        _grpc.Setup(c => c.GetAllUsersAsync(It.IsAny<GetAllUsersRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(usersResp));
        (await sut.GetAllUsersAsync()).Should().HaveCount(1);

        _grpc.Setup(c => c.GetAllUsersAsync(It.IsAny<GetAllUsersRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetAllUsersResponse { Success = false, Message = "no" }));
        (await sut.GetAllUsersAsync()).Should().BeEmpty();

        _grpc.Setup(c => c.GetAllUsersAsync(It.IsAny<GetAllUsersRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetAllUsersResponse>(new Exception("err")));
        (await sut.GetAllUsersAsync()).Should().BeEmpty();

        // GetUserAsync
        _grpc.Setup(c => c.GetEmployeeAsync(It.IsAny<GetEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetEmployeeResponse { Success = true, Employee = u1 }));
        (await sut.GetUserAsync("1"))!.Name.Should().Be("Ana");

        _grpc.Setup(c => c.GetEmployeeAsync(It.IsAny<GetEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetEmployeeResponse { Success = false }));
        (await sut.GetUserAsync("1")).Should().BeNull();

        _grpc.Setup(c => c.GetEmployeeAsync(It.IsAny<GetEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetEmployeeResponse>(new Exception("err")));
        (await sut.GetUserAsync("1")).Should().BeNull();

        // SetUserAsync
        var dto = new DeviceUserDto("1", "Ana", "p", 0, true, "123", new List<DeviceFingerprintDto> { new(1, "T1") }, "F1", "P1");
        _grpc.Setup(c => c.RegisterEmployeeAsync(It.IsAny<RegisterEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new RegisterEmployeeResponse { Success = true }));
        (await sut.SetUserAsync(dto)).Should().BeTrue();

        _grpc.Setup(c => c.RegisterEmployeeAsync(It.IsAny<RegisterEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<RegisterEmployeeResponse>(new Exception("err")));
        (await sut.SetUserAsync(dto)).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_Reset_AndTimeOperations_CoverSuccessAndExceptions()
    {
        var sut = CreateSut();

        // DeleteUserAsync
        _grpc.Setup(c => c.DeleteEmployeeAsync(It.IsAny<DeleteEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new DeleteEmployeeResponse { Success = true }));
        (await sut.DeleteUserAsync("1")).Should().BeTrue();
        _grpc.Setup(c => c.DeleteEmployeeAsync(It.IsAny<DeleteEmployeeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<DeleteEmployeeResponse>(new Exception("err")));
        (await sut.DeleteUserAsync("1")).Should().BeFalse();

        // DeleteUserFingerprintsAsync
        _grpc.Setup(c => c.DeleteUserFingerprintsAsync(It.IsAny<DeleteUserFingerprintsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new DeleteUserFingerprintsResponse { Success = true }));
        (await sut.DeleteUserFingerprintsAsync("1")).Should().BeTrue();
        _grpc.Setup(c => c.DeleteUserFingerprintsAsync(It.IsAny<DeleteUserFingerprintsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<DeleteUserFingerprintsResponse>(new Exception("err")));
        (await sut.DeleteUserFingerprintsAsync("1")).Should().BeFalse();

        // ResetToFactorySettingsAsync
        _grpc.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<ResetToFactorySettingsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new ResetToFactorySettingsResponse { Success = true }));
        (await sut.ResetToFactorySettingsAsync()).Should().BeTrue();
        _grpc.Setup(c => c.ResetToFactorySettingsAsync(It.IsAny<ResetToFactorySettingsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<ResetToFactorySettingsResponse>(new Exception("err")));
        (await sut.ResetToFactorySettingsAsync()).Should().BeFalse();

        // SetDeviceTimeAsync
        _grpc.Setup(c => c.SetDeviceTimeAsync(It.IsAny<SetDeviceTimeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new SetDeviceTimeResponse { Success = true }));
        (await sut.SetDeviceTimeAsync(new DateTime(2026, 10, 5, 10, 0, 0))).Should().BeTrue();
        _grpc.Setup(c => c.SetDeviceTimeAsync(It.IsAny<SetDeviceTimeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<SetDeviceTimeResponse>(new Exception("err")));
        (await sut.SetDeviceTimeAsync(DateTime.Now)).Should().BeFalse();

        // GetDeviceTimeAsync
        _grpc.Setup(c => c.GetDeviceTimeAsync(It.IsAny<GetDeviceTimeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetDeviceTimeResponse { Success = true, DateTime = "2026-10-05T10:20:30" }));
        (await sut.GetDeviceTimeAsync()).Should().Be(new DateTime(2026, 10, 5, 10, 20, 30, DateTimeKind.Unspecified));

        _grpc.Setup(c => c.GetDeviceTimeAsync(It.IsAny<GetDeviceTimeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new GetDeviceTimeResponse { Success = false }));
        (await sut.GetDeviceTimeAsync()).Should().BeNull();

        _grpc.Setup(c => c.GetDeviceTimeAsync(It.IsAny<GetDeviceTimeRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<GetDeviceTimeResponse>(new Exception("err")));
        (await sut.GetDeviceTimeAsync()).Should().BeNull();
    }
}
