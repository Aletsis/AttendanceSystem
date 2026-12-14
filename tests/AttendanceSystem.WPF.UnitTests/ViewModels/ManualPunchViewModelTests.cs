using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Attendance.Commands.RegisterManualAttendance;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Attendance;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ManualPunchViewModelTests
{
    private readonly Mock<IMediator> _mediatorMock = new();

    [Fact]
    public async Task OnDialogOpened_LoadsActiveEmployeesOnly()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "1", FirstName = "Ana", LastName = "A", Status = EmployeeStatus.Alta },
                new EmployeeDto { Id = "2", FirstName = "Beto", LastName = "B", Status = EmployeeStatus.Baja }
            }));

        var sut = new ManualPunchViewModel(_mediatorMock.Object);
        sut.OnDialogOpened(new DialogParameters());
        await Task.Delay(40);

        sut.Employees.Should().ContainSingle().Which.Id.Should().Be("1");
    }

    [Fact]
    public async Task SaveCommand_ValidatesInputsAndSendsRegisterAndRecalculate()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var sut = new ManualPunchViewModel(_mediatorMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        // Missing employee
        sut.SaveCommand.Execute(null);
        await Task.Delay(20);
        sut.ErrorMessage.Should().Contain("empleado");

        // Missing reason
        sut.SelectedEmployee = new EmployeeOption("1", "1 - Ana A");
        sut.Date = DateTime.Today.AddDays(-1);
        sut.Time = DateTime.Today.AddHours(8);
        sut.Reason = " ";
        sut.SaveCommand.Execute(null);
        await Task.Delay(20);
        sut.ErrorMessage.Should().Contain("motivo");

        // Future timestamp
        sut.Date = DateTime.Today.AddDays(2);
        sut.Reason = "Olvidó checar";
        sut.SaveCommand.Execute(null);
        await Task.Delay(20);
        sut.ErrorMessage.Should().Contain("posterior");

        // Valid
        sut.Date = DateTime.Today.AddDays(-1);
        sut.SaveCommand.Execute(null);
        await Task.Delay(40);

        sut.ErrorMessage.Should().BeNull();
        getResult()!.Result.Should().Be(ButtonResult.OK);
        _mediatorMock.Verify(m => m.Send(It.IsAny<RegisterManualAttendanceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void CancelCommand_ClosesWithCancel()
    {
        var sut = new ManualPunchViewModel(_mediatorMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
        sut.CanCloseDialog().Should().BeTrue();
    }
}
