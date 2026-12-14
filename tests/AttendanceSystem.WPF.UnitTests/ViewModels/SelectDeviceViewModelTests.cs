using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Devices.Queries.GetActiveDevices;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class SelectDeviceViewModelTests
{
    [Fact]
    public async Task LoadsActiveDevicesSelectsFirstAndReturnsSelectionOnOk()
    {
        var mediatorMock = new Mock<IMediator>();
        var messageMock = new Mock<IMessageService>();
        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetActiveDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(new[]
            {
                new DeviceDto { DeviceId = "d1", Name = "Reloj 1" },
                new DeviceDto { DeviceId = "d2", Name = "Reloj 2" }
            }));

        var sut = new SelectDeviceViewModel(mediatorMock.Object, messageMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);
        await Task.Delay(40);

        sut.Devices.Should().HaveCount(2);
        sut.SelectedDevice!.DeviceId.Should().Be("d1");
        sut.SelectCommand.CanExecute(null).Should().BeTrue();

        sut.SelectCommand.Execute(null);
        var result = getResult()!;
        result.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<string>("DeviceId").Should().Be("d1");
        result.Parameters.GetValue<string>("DeviceName").Should().Be("Reloj 1");

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }

    [Fact]
    public async Task WhenQueryFails_ShowsErrorAndDisablesSelect()
    {
        var mediatorMock = new Mock<IMediator>();
        var messageMock = new Mock<IMessageService>();
        messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetActiveDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Failure("error"));

        var sut = new SelectDeviceViewModel(mediatorMock.Object, messageMock.Object);
        await Task.Delay(40);

        sut.SelectCommand.CanExecute(null).Should().BeFalse();
        messageMock.Verify(m => m.ShowErrorAsync(It.Is<string>(s => s.Contains("error"))), Times.Once);
    }
}
