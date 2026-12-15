using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Employees.Commands;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.ExternalEmployees;
using AttendanceSystem.Application.Features.ExternalEmployees.Commands;
using AttendanceSystem.Application.Features.ExternalEmployees.Queries;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Employees;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;
using Prism.Navigation.Regions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class EmployeesViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IImportService> _importMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    public EmployeesViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(It.IsAny<string>())).Returns(true);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto
                {
                    Id = "101",
                    FirstName = "Ana",
                    LastName = "Perez",
                    FullName = "Ana Perez",
                    Email = "ana@corp.com",
                    DepartmentName = "TI",
                    PositionName = "Dev",
                    BranchName = "Matriz",
                    Status = EmployeeStatus.Alta
                },
                new EmployeeDto
                {
                    Id = "102",
                    FirstName = "Beto",
                    LastName = "Lopez",
                    FullName = "Beto Lopez",
                    Email = "beto@corp.com",
                    DepartmentName = "RH",
                    PositionName = "Analista",
                    BranchName = "Matriz",
                    Status = EmployeeStatus.Vacaciones
                }
            }));

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetExternalEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<ExternalEmployeeDto>>.Success(new[]
            {
                new ExternalEmployeeDto
                {
                    Id = Guid.NewGuid(),
                    BranchId = Guid.NewGuid(),
                    BranchCode = "EXT",
                    BranchName = "Sucursal Ext",
                    EmployeeNumber = "901",
                    FirstName = "Carlos",
                    LastName = "Ext",
                    Status = EmployeeStatus.Alta
                }
            }));
    }

    private EmployeesViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _importMock.Object,
        _exportMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadEmployees_FiltersBySearchAndStatusAndSwitchesToExternalMode()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.IsInternalMode.Should().BeTrue();
        sut.Employees.Should().HaveCount(2);

        sut.SelectedStatus = "Vacaciones";
        sut.Employees.Should().ContainSingle().Which.Id.Should().Be("102");

        sut.SelectedStatus = "Todos";
        sut.SearchText = "perez";
        sut.Employees.Should().ContainSingle().Which.Id.Should().Be("101");

        sut.SearchText = string.Empty;
        sut.SwitchToExternalCommand.Execute(null);
        await Task.Delay(50);

        sut.IsExternalMode.Should().BeTrue();
        sut.ExternalEmployees.Should().ContainSingle().Which.EmployeeNumber.Should().Be("901");
    }

    [Fact]
    public async Task AddEditAndDeleteEmployee_NavigatesAndSendsDeleteCommand()
    {
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _mediatorMock.Setup(m => m.Send(It.IsAny<DeleteEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var sut = CreateSut();
        await Task.Delay(40);

        var emp = sut.Employees.First(e => e.Id == "101");
        sut.AddEmployeeCommand.Execute(null);
        sut.EditEmployeeCommand.Execute(emp);
        sut.DeleteEmployeeCommand.Execute(emp);
        await Task.Delay(40);

        _navMock.Verify(n => n.NavigateTo("EmployeeDetailView", It.IsAny<NavigationParameters>()), Times.Exactly(2));
        _mediatorMock.Verify(m => m.Send(It.Is<DeleteEmployeeCommand>(c => c.Id == "101"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AddExternalEmployeeCommand_WhenDialogReturnsOk_SendsCreateCommand()
    {
        var branchId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateExternalEmployeeCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<ExternalEmployeeDto>.Success(new ExternalEmployeeDto { Id = Guid.NewGuid(), EmployeeNumber = "999" }));
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _dialogMock
            .Setup(d => d.ShowDialog("ExternalEmployeeDetailDialog", null, It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "BranchId", branchId },
                        { "EmployeeNumber", "999" },
                        { "FirstName", "Ext" },
                        { "LastName", "User" },
                        { "Status", EmployeeStatus.Alta }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(30);

        sut.AddExternalEmployeeCommand.Execute(null);
        await Task.Delay(40);

        _mediatorMock.Verify(
            m => m.Send(It.Is<CreateExternalEmployeeCommand>(c => c.EmployeeNumber == "999"), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
