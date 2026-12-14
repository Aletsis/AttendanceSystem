using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.DownloadFromDevice;
using AttendanceSystem.Application.Features.Devices.Commands.ResetDeviceToFactory;
using AttendanceSystem.Application.Features.Devices.Commands.SetDeviceTime;
using AttendanceSystem.Application.Features.Devices.Queries.GetDeviceUsers;
using AttendanceSystem.Application.Features.DownloadLogs.Queries.GetDownloadLogs;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DeviceAdvancedDetailsViewModelTests
{
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    public DeviceAdvancedDetailsViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.DevicesManage)).Returns(true);
        _authMock.SetupGet(a => a.CurrentUserId).Returns("u1");
        _authMock.SetupGet(a => a.CurrentUserName).Returns("admin");
    }

    [Fact]
    public async Task OnDialogOpened_ExposesDeviceMetadataCapacitiesAndLoadsHistory()
    {
        var devId = Guid.NewGuid().ToString();
        var log = DownloadLog.Create(DeviceId.From(devId), DownloadType.Manual, "u1", "admin");
        log.MarkAsSuccessful(10, 5);

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetDownloadLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadLog>>.Success(new[] { log }));

        var sut = new DeviceAdvancedDetailsViewModel(_mediatorMock.Object, _dialogMock.Object, _messageMock.Object, _authMock.Object);
        var device = new DeviceDto
        {
            DeviceId = devId,
            Name = "Reloj A",
            IpAddress = "192.168.1.1",
            Port = 4370,
            Brand = DeviceBrand.ZKTeco,
            DownloadMethod = DeviceDownloadMethod.Sdk,
            IsActive = true,
            Status = "Online",
            AttendanceRecordCount = 950,
            AttendanceRecordCapacity = 1000
        };

        sut.OnDialogOpened(new DialogParameters { { "Device", device } });
        await Task.Delay(40);

        sut.Name.Should().Be("Reloj A");
        sut.Address.Should().Be("192.168.1.1:4370");
        sut.StatusKind.Should().Be("online");
        sut.SupportsRealtime.Should().BeTrue();
        sut.Capacities.Should().HaveCount(4);
        sut.Capacities[0].IsAlmostFull.Should().BeTrue();
        sut.DownloadHistory.Should().ContainSingle();
    }

    [Fact]
    public async Task Actions_LoadUsersSetTimeResetAndClearLogs_WorkAsExpected()
    {
        var devId = Guid.NewGuid().ToString();
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetDownloadLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DownloadLog>>.Success(Array.Empty<DownloadLog>()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetDeviceUsersQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<DeviceUserDto>>.Success(new[] { new DeviceUserDto("1", "Juan", "", 0, true) }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<SetDeviceTimeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock.Setup(m => m.Send(It.IsAny<ResetDeviceToFactoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DownloadResultDto>.Success(new DownloadResultDto(devId, 10, DateTime.UtcNow, LogsCleared: true)));

        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        var sut = new DeviceAdvancedDetailsViewModel(_mediatorMock.Object, _dialogMock.Object, _messageMock.Object, _authMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters
        {
            {
                "Device",
                new DeviceDto
                {
                    DeviceId = devId,
                    Name = "Reloj B",
                    DownloadMethod = DeviceDownloadMethod.Sdk,
                    IsActive = true
                }
            }
        });
        await Task.Delay(30);

        sut.LoadUsersCommand.Execute(null);
        sut.SetTimeCommand.Execute(null);
        sut.ResetToFactoryCommand.Execute(null);
        sut.ClearLogsCommand.Execute(null);
        await Task.Delay(50);

        sut.DeviceUsers.Should().ContainSingle();
        sut.UsersSummary.Should().Contain("1 usuario(s)");
        _mediatorMock.Verify(m => m.Send(It.IsAny<SetDeviceTimeCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<ResetDeviceToFactoryCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<DownloadFromDeviceCommand>(c => c.ClearDeviceAfterDownload), It.IsAny<CancellationToken>()), Times.Once);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.OK);
    }

    [Fact]
    public void CapacityItem_HandlesKnownAndUnknownCapacity()
    {
        var full = new CapacityItem("Checadas", "History", 90, 100);
        full.HasCapacity.Should().BeTrue();
        full.Percent.Should().Be(90);
        full.IsAlmostFull.Should().BeTrue();

        var unknown = new CapacityItem("Rostros", "InvalidIcon", null, null);
        unknown.HasCapacity.Should().BeFalse();
        unknown.CountText.Should().Be("—");
        unknown.CapacityText.Should().Be("Capacidad desconocida");
    }
}
