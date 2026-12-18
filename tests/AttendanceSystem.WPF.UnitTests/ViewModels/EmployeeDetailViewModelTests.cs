using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Employees;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Navigation.Regions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class EmployeeDetailViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _deptId = Guid.NewGuid();
    private readonly Guid _posId = Guid.NewGuid();
    private readonly Guid _shiftId = Guid.NewGuid();

    public EmployeeDetailViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(true);
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _mediatorMock.Setup(m => m.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new[]
            {
                new DepartmentDto(_deptId, "TI", null, new List<Guid> { _posId })
            }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new[]
            {
                new PositionDto(_posId, "Dev", null, 15000m, false)
            }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new[]
            {
                new BranchDto(_branchId, "S1", "Matriz", null, false, null)
            }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(new[]
            {
                new ShiftDto(_shiftId, "Matutino", TimeSpan.FromHours(8), TimeSpan.FromHours(16), 10, TimeSpan.FromHours(8), ShiftType.Matutino, new List<ShiftDayDto>(), false, 0)
            }));
    }

    private EmployeeDetailViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _authMock.Object);

    [Fact]
    public void Properties_ComputeInitialsRestDaysOvertimeResetAndCancelNavigatesBack()
    {
        var sut = CreateSut();

        sut.Initials.Should().Be("—");
        sut.FirstName = "Ana";
        sut.LastName = "Gomez";
        sut.Initials.Should().Be("AG");

        sut.RestDays.Single(d => d.Value == 0).IsSelected = true;
        sut.RestDaysSummary.Should().Contain("Domingo");

        sut.OvertimeAuthorized = true;
        sut.SelectedOvertimeCapType = OvertimeCapType.Daily;
        sut.OvertimeCapMinutes = 120;
        sut.CalculateOvertimeBeforeEntry = true;

        sut.OvertimeAuthorized = false;
        sut.SelectedOvertimeCapType.Should().Be(OvertimeCapType.None);
        sut.OvertimeCapMinutes.Should().BeNull();
        sut.CalculateOvertimeBeforeEntry.Should().BeFalse();

        sut.CancelCommand.Execute(null);
        _navMock.Verify(n => n.GoBack(), Times.Once);
    }

    [Fact]
    public async Task SaveCommand_WithMissingRequiredFields_SelectsTabAndShowsValidationError()
    {
        var sut = CreateSut();

        sut.SaveCommand.Execute(null);
        await Task.Delay(30);

        sut.SelectedTabIndex.Should().Be(EmployeeDetailViewModel.GeneralTab);
        _messageMock.Verify(m => m.ShowErrorAsync(It.Is<string>(s => s.Contains("número de empleado"))), Times.Once);
    }

    [Fact]
    public async Task CreateEmployee_WithValidData_SendsCreateCommandAndNavigatesBack()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(new EmployeeDto { Id = "E100" }));

        var sut = CreateSut();
        var navServiceMock = new Mock<IRegionNavigationService>();
        var context = new NavigationContext(navServiceMock.Object, new Uri("EmployeeDetailView", UriKind.Relative), new NavigationParameters());

        sut.OnNavigatedTo(context);
        await Task.Delay(50);

        sut.Id = "E100";
        sut.FirstName = "Mario";
        sut.LastName = "Bros";
        sut.Curp = "borm900115hdfrns01";
        sut.SelectedBranchId = _branchId.ToString();
        sut.SelectedDepartmentId = _deptId.ToString();
        sut.SelectedPositionId = _posId.ToString();
        sut.SelectedShiftType = ShiftType.Matutino;
        sut.SelectedShiftId = _shiftId.ToString();

        sut.SaveCommand.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(
            m => m.Send(It.Is<CreateEmployeeCommand>(c => c.Id == "E100" && c.FirstName == "Mario" && c.Curp == "BORM900115HDFRNS01"), It.IsAny<CancellationToken>()),
            Times.Once);
        _navMock.Verify(n => n.GoBack(), Times.Once);
    }

    [Fact]
    public async Task EditEmployee_LoadsEmployeeDetectsDatedChangeAndSendsUpdateCommand()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeByIdQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(new EmployeeDto
            {
                Id = "E200",
                FirstName = "Laura",
                LastName = "Diaz",
                Email = "laura@corp.com",
                BranchId = _branchId,
                DepartmentId = _deptId,
                PositionId = _posId,
                ShiftType = ShiftType.Matutino,
                ScheduleId = _shiftId,
                Status = EmployeeStatus.Alta,
                HireDate = DateTime.Today.AddYears(-1)
            }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetEmployeeAuditLogsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeAuditLogDto>>.Success(Array.Empty<EmployeeAuditLogDto>()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<UpdateEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeDto>.Success(new EmployeeDto { Id = "E200" }));

        var sut = CreateSut();
        var navServiceMock = new Mock<IRegionNavigationService>();
        var context = new NavigationContext(
            navServiceMock.Object,
            new Uri("EmployeeDetailView", UriKind.Relative));
        context.Parameters.Add("EmployeeId", "E200");

        sut.OnNavigatedTo(context);
        for (var i = 0; i < 20 && !sut.IsEditMode; i++)
        {
            await Task.Delay(25);
        }

        sut.IsEditMode.Should().BeTrue();
        sut.HasDatedChange.Should().BeFalse();

        sut.Status = EmployeeStatus.Vacaciones;
        sut.StartsLeave.Should().BeTrue();
        sut.HasDatedChange.Should().BeTrue();
        sut.EffectiveFrom = DateTime.Today;
        sut.LeaveTo = DateTime.Today.AddDays(5);

        sut.SaveCommand.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(
            m => m.Send(It.Is<UpdateEmployeeCommand>(c => c.Id == "E200" && c.Status == EmployeeStatus.Vacaciones && c.EffectiveFrom == DateTime.Today), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
