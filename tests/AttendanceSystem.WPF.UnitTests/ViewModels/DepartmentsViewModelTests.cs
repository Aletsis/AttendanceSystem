using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Departments.Commands.CreateDepartment;
using AttendanceSystem.Application.Features.Departments.Commands.DeleteDepartment;
using AttendanceSystem.Application.Features.Departments.Commands.UpdateDepartment;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Departments;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DepartmentsViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IImportService> _importMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _dept1Id = Guid.NewGuid();
    private readonly Guid _dept2Id = Guid.NewGuid();

    public DepartmentsViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.DepartmentsManage)).Returns(true);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new[]
            {
                new DepartmentDto(_dept1Id, "Sistemas", "TI", new List<Guid>()),
                new DepartmentDto(_dept2Id, "Ventas", "Comercial", new List<Guid>())
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "E1", DepartmentId = _dept1Id }
            }));
    }

    private DepartmentsViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _importMock.Object,
        _exportMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadDepartments_PopulatesEmployeeCountsAndFilters()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.Departments.Should().HaveCount(2);
        sut.Departments.Single(d => d.Id == _dept1Id).EmployeeCount.Should().Be(1);

        sut.SearchText = "comercial";
        sut.Departments.Should().ContainSingle().Which.Name.Should().Be("Ventas");
    }

    [Fact]
    public async Task AddEditAndDeleteDepartmentCommands_SendExpectedCommands()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateDepartmentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<UpdateDepartmentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Unit>.Success(Unit.Value));
        _mediatorMock.Setup(m => m.Send(It.IsAny<DeleteDepartmentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

        _dialogMock
            .Setup(d => d.ShowDialog("DepartmentDetailDialog", It.IsAny<IDialogParameters?>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Name", "Finanzas" },
                        { "Description", "Contabilidad" },
                        { "PositionIds", new List<Guid>() }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(40);

        sut.AddDepartmentCommand.Execute(null);
        sut.EditDepartmentCommand.Execute(sut.Departments.First(d => d.Id == _dept1Id));
        sut.DeleteDepartmentCommand.Execute(sut.Departments.First(d => d.Id == _dept2Id));
        await Task.Delay(50);

        _mediatorMock.Verify(m => m.Send(It.Is<CreateDepartmentCommand>(c => c.Name == "Finanzas"), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<UpdateDepartmentCommand>(c => c.Id == _dept1Id), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<DeleteDepartmentCommand>(c => c.Id == _dept2Id), It.IsAny<CancellationToken>()), Times.Once);
    }
}
