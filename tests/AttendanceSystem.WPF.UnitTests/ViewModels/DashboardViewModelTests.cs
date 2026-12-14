using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Queries.GetUnmatchedPunches;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Application.Features.Shifts.Commands.CheckScheduleIntegrity;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Dashboard;
using AttendanceSystem.WPF.Views.Attendance;
using AttendanceSystem.WPF.Views.Devices;
using AttendanceSystem.WPF.Views.Employees;
using FluentAssertions;
using MediatR;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DashboardViewModelTests
{
    private readonly Mock<IAuthenticationStateService> _authMock = new();
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();

    public DashboardViewModelTests()
    {
        _authMock.SetupGet(a => a.CurrentUserName).Returns("admin");
        _authMock.SetupGet(a => a.CurrentUserRoles).Returns(new[] { AppRoles.Administrator });
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(true);
    }

    [Fact]
    public async Task LoadDashboard_PopulatesEmployeesAttendanceDevicesAndAlerts()
    {
        var today = DateTime.Today;
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "E1", Status = EmployeeStatus.Alta },
                new EmployeeDto { Id = "E2", Status = EmployeeStatus.Baja }
            }));

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new AttendanceReportViewDto { Date = today, HasPunches = true, IsAbsent = false, LateMinutes = 0 },
                new AttendanceReportViewDto { Date = today, HasPunches = true, IsAbsent = false, LateMinutes = 10 },
                new AttendanceReportViewDto { Date = today, HasPunches = false, IsAbsent = true }
            });

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(new[]
            {
                new DeviceDto
                {
                    DeviceId = "D1",
                    Name = "Reloj Entrada",
                    IsActive = true,
                    Status = "Online",
                    DownloadMethod = DeviceDownloadMethod.Sdk,
                    AttendanceRecordCapacity = 100,
                    AttendanceRecordCount = 95,
                    LastDownloadAt = DateTime.UtcNow.AddHours(-1)
                }
            }));

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetScheduleAlertsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new ScheduleAlertDto(Guid.NewGuid(), DateTime.UtcNow, "Turno sin horario") });

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetUnmatchedPunchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UnmatchedPunchDto> { new("999", null, default, "Reloj 1", "", 1, DateOnly.FromDateTime(today), DateOnly.FromDateTime(today)) });

        var sut = new DashboardViewModel(_authMock.Object, _navMock.Object, _mediatorMock.Object);
        await Task.Delay(50);

        sut.WelcomeMessage.Should().Be("Hola, admin");
        sut.ActiveEmployees.Should().Be(1);
        sut.OnTimeToday.Should().Be(1);
        sut.LateToday.Should().Be(1);
        sut.AbsentToday.Should().Be(1);
        sut.PresentToday.Should().Be(2);
        sut.WeekBars.Should().HaveCount(7);
        sut.HasWeekData.Should().BeTrue();
        sut.TotalDevices.Should().Be(1);
        sut.OnlineDevices.Should().Be(1);
        sut.AlmostFullDevices.Should().Be(1);
        sut.DevicesNeedAttention.Should().BeTrue();
        sut.ScheduleAlerts.Should().ContainSingle().Which.Should().Be("Turno sin horario");
        sut.UnmatchedPunches.Should().Be(1);
        sut.HasPending.Should().BeTrue();
        sut.StatsError.Should().BeNull();
    }

    [Fact]
    public async Task LoadDashboard_WhenMediatorThrows_SetsStatsError()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB caída"));

        var sut = new DashboardViewModel(_authMock.Object, _navMock.Object, _mediatorMock.Object);
        await Task.Delay(50);

        sut.StatsError.Should().Contain("DB caída");
        sut.IsBusy.Should().BeFalse();
    }

    [Fact]
    public void NavigationCommands_NavigateToExpectedViews()
    {
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(false);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(Array.Empty<EmployeeDto>()));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetScheduleAlertsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ScheduleAlertDto>());

        var sut = new DashboardViewModel(_authMock.Object, _navMock.Object, _mediatorMock.Object);

        sut.OpenAttendanceCommand.Execute(null);
        sut.OpenDevicesCommand.Execute(null);
        sut.OpenEmployeesCommand.Execute(null);

        _navMock.Verify(n => n.NavigateTo(nameof(AttendanceView)), Times.Once);
        _navMock.Verify(n => n.NavigateTo(nameof(DevicesView)), Times.Once);
        _navMock.Verify(n => n.NavigateTo(nameof(EmployeesView)), Times.Once);
    }

    [Fact]
    public void DayBar_ComputesRateBarHeightAndLabels()
    {
        var todayBar = new DayBar(DateTime.Today, 4, 3, 1, 1, isToday: true);
        todayBar.Label.Should().Be("Hoy");
        todayBar.Rate.Should().Be(75);
        todayBar.ValueText.Should().Be("75%");
        todayBar.BarHeight.Should().Be(90);

        var emptyBar = new DayBar(DateTime.Today.AddDays(-1), 0, 0, 0, 0, isToday: false);
        emptyBar.ValueText.Should().Be("—");
        emptyBar.BarHeight.Should().Be(2);
    }
}
