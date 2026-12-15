using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.DownloadFromDevice;
using AttendanceSystem.Application.Features.Devices.Commands.CreateDevice;
using AttendanceSystem.Application.Features.Devices.Commands.DeleteDevice;
using AttendanceSystem.Application.Features.Devices.Commands.ImportUsersFromDevice;
using AttendanceSystem.Application.Features.Devices.Commands.RefreshDeviceInfo;
using AttendanceSystem.Application.Features.Devices.Commands.UpdateDevice;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DevicesViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _dev1Id = Guid.NewGuid();
    private readonly Guid _dev2Id = Guid.NewGuid();

    public DevicesViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.DevicesManage)).Returns(true);
        _authMock.SetupGet(a => a.CurrentUserId).Returns("u1");
        _authMock.SetupGet(a => a.CurrentUserName).Returns("admin");

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<IEnumerable<DeviceDto>>.Success(new[]
            {
                new DeviceDto
                {
                    DeviceId = _dev1Id.ToString(),
                    Name = "Reloj Principal",
                    IpAddress = "192.168.1.10",
                    Port = 4370,
                    Location = "Matriz",
                    IsActive = true,
                    Status = "Online"
                },
                new DeviceDto
                {
                    DeviceId = _dev2Id.ToString(),
                    Name = "Reloj Bodega",
                    IpAddress = "192.168.1.20",
                    Port = 4370,
                    Location = "Bodega",
                    IsActive = false,
                    Status = "Offline"
                }
            }));
    }

    private DevicesViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadDevices_PopulatesAndFiltersBySearchText()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.CanManage.Should().BeTrue();
        sut.Devices.Should().HaveCount(2);
        sut.Devices.Single(d => d.Id == _dev2Id.ToString()).Status.Should().Be("Inactivo");

        sut.SearchText = "192.168.1.20";
        sut.Devices.Should().ContainSingle().Which.Name.Should().Be("Reloj Bodega");
    }

    [Fact]
    public async Task AddEditDeleteTestSyncAndViewDetails_InvokeExpectedCommands()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<UpdateDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock.Setup(m => m.Send(It.IsAny<DeleteDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<DeleteDeviceOutcome>.Success(DeleteDeviceOutcome.Deactivated));
        _mediatorMock.Setup(m => m.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock.Setup(m => m.Send(It.IsAny<ImportUsersFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<int>.Success(12));
        _mediatorMock.Setup(m => m.Send(It.IsAny<DownloadFromDeviceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<DownloadResultDto>.Success(new DownloadResultDto(_dev1Id.ToString(), 25, DateTime.UtcNow)));

        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

        _dialogMock
            .Setup(d => d.ShowDialog("DeviceDetailDialog", It.IsAny<IDialogParameters?>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Name", "Nuevo Reloj" },
                        { "IpAddress", "10.0.0.5" },
                        { "Port", 4370 },
                        { "Location", "Lobby" },
                        { "Brand", DeviceBrand.ZKTeco },
                        { "ShouldClearAfterDownload", false },
                        { "DownloadMethod", DeviceDownloadMethod.Sdk },
                        { "SerialNumber", "SN1" },
                        { "Username", "" },
                        { "Password", "" },
                        { "TimeZoneId", "" },
                        { "RealtimeEnabled", true }
                    }
                });
            });

        _dialogMock
            .Setup(d => d.ShowDialog("DownloadLogsRangeDialog", null, It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "FromDate", DateTime.Today.AddDays(-1) },
                        { "ToDate", DateTime.Today }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(50);

        var first = sut.Devices.First(d => d.Id == _dev1Id.ToString());
        sut.AddDeviceCommand.Execute(null);
        sut.EditDeviceCommand.Execute(first);
        sut.DeleteDeviceCommand.Execute(first);
        sut.TestConnectionCommand.Execute(first);
        sut.DownloadLogsCommand.Execute(first);
        sut.SyncEmployeesCommand.Execute(first);
        sut.ViewDetailsCommand.Execute(first);
        await Task.Delay(60);

        _mediatorMock.Verify(m => m.Send(It.IsAny<CreateDeviceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<UpdateDeviceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<DeleteDeviceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<RefreshDeviceInfoCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<DownloadFromDeviceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<ImportUsersFromDeviceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _dialogMock.Verify(d => d.ShowDialog("DeviceAdvancedDetailsDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()), Times.Once);
    }
}
