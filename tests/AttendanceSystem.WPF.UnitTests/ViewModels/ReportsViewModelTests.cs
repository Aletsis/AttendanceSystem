using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Reports.Queries.GetAttendanceReport;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Reports;
using FluentAssertions;
using MediatR;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ReportsViewModelTests
{
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    public ReportsViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.ReportsPayrollExport)).Returns(true);
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(Array.Empty<BranchDto>()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(Array.Empty<DepartmentDto>()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(Array.Empty<EmployeeDto>()));
    }

    private ReportsViewModel CreateSut() => new(
        _messageMock.Object,
        _mediatorMock.Object,
        _exportMock.Object,
        _authMock.Object);

    [Fact]
    public void PayrollReports_IncludedOnlyWhenUserHasPayrollPermission()
    {
        var withPermission = CreateSut();
        withPermission.Reports.Should().Contain(r => r.Kind == ReportKind.Contpaqi);
        withPermission.Reports.Should().Contain(r => r.Kind == ReportKind.AspelNoi);

        _authMock.Setup(a => a.HasPermission(Permissions.ReportsPayrollExport)).Returns(false);
        var withoutPermission = CreateSut();
        withoutPermission.Reports.Should().NotContain(r => r.Kind == ReportKind.Contpaqi);
    }

    [Fact]
    public void SelectingReportKind_UpdatesFormatsAndOptionFlags()
    {
        var sut = CreateSut();

        sut.SelectedReport = sut.Reports.First(r => r.Kind == ReportKind.Cards);
        sut.Formats.Should().Equal("PDF");
        sut.ShowCardOptions.Should().BeTrue();
        sut.ShowDepartment.Should().BeFalse();

        sut.SelectedReport = sut.Reports.First(r => r.Kind == ReportKind.Absences);
        sut.Formats.Should().Equal("Excel");
        sut.ShowDetailed.Should().BeTrue();
    }

    [Fact]
    public async Task PreviewCommand_PopulatesDataViewAndClearsOnFilterChange()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAttendanceReportQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new AttendanceReportViewDto
                {
                    EmployeeId = "1",
                    EmployeeName = "Ana",
                    Date = DateTime.Today,
                    BranchName = "Matriz",
                    DepartmentName = "TI",
                    TotalWorkedMinutes = 480
                }
            });

        var sut = CreateSut();
        await Task.Delay(50);

        sut.PreviewCommand.Execute(null);
        await Task.Delay(80);

        sut.HasPreview.Should().BeTrue();
        sut.Preview!.Count.Should().Be(1);
        sut.PreviewSummary.Should().Contain("1 empleado(s)");

        sut.SelectedFormat = "PDF";
        sut.HasPreview.Should().BeFalse();
        sut.PreviewSummary.Should().BeEmpty();
    }
}
