using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.ManuallyAssignAttendance;
using AttendanceSystem.Application.Features.Attendance.Decisions;
using AttendanceSystem.Application.Features.Attendance.Queries.GetAttendanceLogs;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Attendance;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class PunchLogViewModelTests
{
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();

    public PunchLogViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(true);
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "10", FirstName = "Ana", LastName = "Perez" }
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<IEnumerable<ShiftDto>>.Success(new[]
            {
                new ShiftDto(Guid.NewGuid(), "Matutino", TimeSpan.FromHours(8), TimeSpan.FromHours(16), 10, TimeSpan.FromHours(8), ShiftType.Matutino, new List<ShiftDayDto>(), false, 0)
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAttendanceLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new AttendanceLogViewDto
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = "10",
                    EmployeeName = "Ana Perez",
                    CheckTime = DateTime.Today.AddHours(8),
                    EntryType = "Entrada",
                    IsManual = true,
                    RegisteredBy = "admin",
                    ManualReason = "Olvido"
                }
            });
    }

    private PunchLogViewModel CreateSut() => new(
        _messageMock.Object,
        _mediatorMock.Object,
        _authMock.Object,
        _exportMock.Object,
        _dialogMock.Object);

    [Fact]
    public async Task Initialize_LoadsEmployeesShiftsRowsAndNavigatesDays()
    {
        var sut = CreateSut();
        await Task.Delay(60);

        sut.Employees.Should().HaveCount(2);
        sut.ShiftActions.Should().ContainSingle();
        sut.Rows.Should().ContainSingle();
        sut.Summary.Should().Contain("1 marcaje(s)");
        sut.Rows[0].Kind.Should().Be("in");
        sut.Rows[0].HasActions.Should().BeTrue();

        var initialDate = sut.SelectedDate;
        sut.PreviousDayCommand.Execute(null);
        sut.SelectedDate.Should().Be(initialDate.AddDays(-1));
        sut.NextDayCommand.Execute(null);
        sut.SelectedDate.Should().Be(initialDate);
    }

    [Fact]
    public async Task RowAssignAction_AsksReasonAndSendsManuallyAssignCommand()
    {
        _dialogMock
            .Setup(d => d.ShowDialog("ReasonDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters { { "Reason", "Ajuste RH" } }
                });
            });
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<ManuallyAssignAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(1, true, null)));

        var sut = CreateSut();
        await Task.Delay(60);

        // First action is "Asignar como entrada"
        sut.Rows[0].Actions[0].Command.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(
            m => m.Send(It.Is<ManuallyAssignAttendanceCommand>(c => c.EmployeeId == "10" && c.Reason == "Ajuste RH"), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public void PunchRowItem_VoidedRowHasNoActionsAndSetsVoidText()
    {
        var item = new PunchRowItem(
            new AttendanceLogViewDto
            {
                EmployeeId = "1",
                EmployeeName = "Test",
                CheckTime = DateTime.Today.AddHours(9),
                EntryType = "Salida",
                IsVoided = true,
                WasCorrected = true,
                VoidedBy = "rh",
                VoidReason = "Error"
            },
            canAdjust: true,
            (_, _) => Task.CompletedTask);

        item.Kind.Should().Be("out");
        item.HasActions.Should().BeFalse();
        item.VoidText.Should().Be("Corregido (no cuenta)");
        item.VoidTooltip.Should().Contain("rh");
    }
}
