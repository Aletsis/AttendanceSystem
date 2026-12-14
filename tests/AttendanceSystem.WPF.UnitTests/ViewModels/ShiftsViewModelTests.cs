using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Shifts.Commands.CreateShift;
using AttendanceSystem.Application.Features.Shifts.Commands.DeleteShift;
using AttendanceSystem.Application.Features.Shifts.Commands.UpdateShift;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Shifts;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ShiftsViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _shift1Id = Guid.NewGuid();
    private readonly Guid _shift2Id = Guid.NewGuid();

    public ShiftsViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.ShiftsManage)).Returns(true);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new[]
            {
                new ShiftDto(_shift1Id, "Matutino", new TimeSpan(8, 0, 0), new TimeSpan(16, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino, new List<ShiftDayDto>(), false, 0),
                new ShiftDto(_shift2Id, "Nocturno", new TimeSpan(22, 0, 0), new TimeSpan(6, 0, 0), 15, TimeSpan.FromHours(8), ShiftType.Nocturno, new List<ShiftDayDto>(), false, 0)
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "E1", ScheduleId = _shift1Id }
            }));
    }

    private ShiftsViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadShifts_PopulatesListItemsAndFilters()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.Shifts.Should().HaveCount(2);
        sut.Shifts.Single(s => s.Id == _shift1Id).EmployeeCount.Should().Be(1);
        sut.Shifts.Single(s => s.Id == _shift2Id).IsNightShift.Should().BeTrue();

        sut.SearchText = "noct";
        sut.Shifts.Should().ContainSingle().Which.Id.Should().Be(_shift2Id);
    }

    [Fact]
    public async Task AddEditAndDeleteShiftCommands_SendExpectedCommands()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateShiftCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<UpdateShiftCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _mediatorMock.Setup(m => m.Send(It.IsAny<DeleteShiftCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

        _dialogMock
            .Setup(d => d.ShowDialog("ShiftDetailDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Name", "Vespertino" },
                        { "StartTime", new TimeSpan(14, 0, 0) },
                        { "ToleranceMinutes", 10 },
                        { "WorkHours", TimeSpan.FromHours(8) },
                        { "ShiftType", ShiftType.Vespertino },
                        { "Days", new List<ShiftDayDto>() },
                        { "RoundingsEnabled", false },
                        { "RoundingInterval", 15 }
                    }
                });
            });

        _dialogMock
            .Setup(d => d.ShowDialog("EffectiveDateDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters { { "EffectiveDate", DateTime.Today } }
                });
            });

        var sut = CreateSut();
        await Task.Delay(40);

        sut.AddShiftCommand.Execute(null);
        sut.EditShiftCommand.Execute(sut.Shifts.First(s => s.Id == _shift1Id));
        sut.DeleteShiftCommand.Execute(sut.Shifts.First(s => s.Id == _shift2Id));
        await Task.Delay(50);

        _mediatorMock.Verify(m => m.Send(It.Is<CreateShiftCommand>(c => c.Name == "Vespertino"), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<UpdateShiftCommand>(c => c.Id == _shift1Id && c.RecalculateFrom == DateTime.Today), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.IsAny<DeleteShiftCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
