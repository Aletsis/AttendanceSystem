using System.Windows.Media;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceByDownloadLog;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DownloadLogDetailsViewModelTests
{
    [Fact]
    public async Task OnDialogOpened_ExposesLogPropertiesAndLazyLoadsImportedRecords()
    {
        var mediatorMock = new Mock<IMediator>();
        var messageMock = new Mock<IMessageService>();
        var log = DownloadLog.Create(DeviceId.From(Guid.NewGuid().ToString()), DownloadType.Manual, "u1", "admin");
        log.MarkAsSuccessful(20, 5);

        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAttendanceByDownloadLogQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new AttendanceLogViewDto { EmployeeId = "100", EmployeeName = "Ana" } });

        var sut = new DownloadLogDetailsViewModel(mediatorMock.Object, messageMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters
        {
            { "Log", log },
            { "DeviceName", "Reloj 1" }
        });

        sut.DeviceName.Should().Be("Reloj 1");
        sut.StatusText.Should().Be("Exitoso");
        sut.StatusColor.Should().Be(Brushes.Green);
        sut.TotalRecords.Should().Be(20);
        sut.NewRecords.Should().Be(5);
        sut.HasError.Should().BeFalse();

        sut.ShowRecords = true;
        await Task.Delay(40);

        sut.ImportedRecords.Should().ContainSingle().Which.EmployeeName.Should().Be("Ana");

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.OK);
    }

    [Fact]
    public void FailedLog_SetsRedStatusAndErrorMessage()
    {
        var log = DownloadLog.Create(DeviceId.From(Guid.NewGuid().ToString()), DownloadType.Manual);
        log.MarkAsFailed("Timeout");

        var sut = new DownloadLogDetailsViewModel(new Mock<IMediator>().Object, new Mock<IMessageService>().Object);
        sut.OnDialogOpened(new DialogParameters
        {
            { "Log", log },
            { "DeviceName", "Reloj 2" }
        });

        sut.StatusText.Should().Be("Fallido");
        sut.StatusColor.Should().Be(Brushes.Red);
        sut.HasError.Should().BeTrue();
        sut.ErrorMessage.Should().Be("Timeout");
    }
}
