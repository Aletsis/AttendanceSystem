using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.ProcessDailyAttendance;
using AttendanceSystem.Application.Features.Attendance.Decisions;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Attendance;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class AttendanceViewModelTests
{
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    public AttendanceViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(true);
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowWarningAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AttendanceSystem.Application.Common.Result<IEnumerable<BranchDto>>.Success(new[]
            {
                new BranchDto(Guid.NewGuid(), "S1", "Matriz", null, false, null)
            }));

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new AttendanceReportViewDto
                {
                    EmployeeId = "10",
                    EmployeeName = "Ana Perez",
                    Date = DateTime.Today,
                    IsAbsent = false,
                    LateMinutes = 12,
                    RawOvertimeMinutes = 60,
                    EmployeeOvertimeAuthorized = false,
                    OvertimeAuthorized = false
                },
                new AttendanceReportViewDto
                {
                    EmployeeId = "20",
                    EmployeeName = "Luis Gomez",
                    Date = DateTime.Today,
                    IsAbsent = true
                }
            });

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetClosedPeriodsInRangeQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendancePeriod>());
    }

    private AttendanceViewModel CreateSut() => new(
        _messageMock.Object,
        _mediatorMock.Object,
        _exportMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task Initialize_LoadsRowsComputesTotalsAndAppliesFilters()
    {
        var sut = CreateSut();
        await Task.Delay(60);

        sut.Branches.Should().HaveCount(2);
        sut.DaysCount.Should().Be(2);
        sut.AbsencesCount.Should().Be(1);
        sut.LatesCount.Should().Be(1);
        sut.PendingCount.Should().Be(1);

        sut.SelectedFilter = AttendanceViewModel.RowFilter.Absences;
        sut.Rows.Should().ContainSingle().Which.Source.EmployeeId.Should().Be("20");

        sut.SelectedFilter = AttendanceViewModel.RowFilter.All;
        sut.SearchText = "ana";
        sut.Rows.Should().ContainSingle().Which.Source.EmployeeId.Should().Be("10");
    }

    [Fact]
    public async Task CalculateAttendanceAndManualEntry_InvokeMediatorAndDialog()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        _dialogMock
            .Setup(d => d.ShowDialog("ManualPunchDialog", null, It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "CheckTime", DateTime.Today.AddHours(8) },
                        { "EmployeeName", "10 - Ana Perez" }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(50);

        sut.CalculateAttendanceCommand.Execute(null);
        sut.ManualEntryCommand.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(m => m.Send(It.IsAny<ProcessDailyAttendanceCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _messageMock.Verify(m => m.ShowSuccessAsync(It.Is<string>(s => s.Contains("Días procesados: 5"))), Times.Once);
        _messageMock.Verify(m => m.ShowSuccessAsync(It.Is<string>(s => s.Contains("Marcaje registrado"))), Times.Once);
    }

    [Fact]
    public async Task OvertimeRowAction_SendsAuthorizationCommand()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<SetDailyOvertimeAuthorizationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(new AttendanceDecisionOutcome(1, true, null)));

        var sut = CreateSut();
        await Task.Delay(60);

        var row = sut.Rows.First(r => r.Source.EmployeeId == "10");
        row.OvertimeActions.Should().NotBeEmpty();
        row.OvertimeActions[0].Command.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(
            m => m.Send(It.Is<SetDailyOvertimeAuthorizationCommand>(c => c.EmployeeId == "10" && c.OvertimeAuthorized == true), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
