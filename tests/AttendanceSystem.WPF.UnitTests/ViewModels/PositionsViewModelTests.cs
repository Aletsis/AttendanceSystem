using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Departments.Queries.GetDepartments;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Positions.Commands.CreatePosition;
using AttendanceSystem.Application.Features.Positions.Commands.DeletePosition;
using AttendanceSystem.Application.Features.Positions.Commands.UpdatePosition;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Positions;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class PositionsViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IImportService> _importMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _pos1Id = Guid.NewGuid();
    private readonly Guid _pos2Id = Guid.NewGuid();

    public PositionsViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.PositionsManage)).Returns(true);
        _authMock.Setup(a => a.HasPermission(Permissions.PositionsDelete)).Returns(true);

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new[]
            {
                new PositionDto(_pos1Id, "Supervisor", "Planta", 15000m, true),
                new PositionDto(_pos2Id, "Operador", "Línea", 10000m, false)
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetDepartmentsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DepartmentDto>>.Success(new[]
            {
                new DepartmentDto(Guid.NewGuid(), "Producción", null, new List<Guid> { _pos1Id })
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "E1", PositionId = _pos1Id }
            }));
    }

    private PositionsViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _importMock.Object,
        _exportMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadPositions_ResolvesDepartmentAndEmployeeCountAndFilters()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.CanManage.Should().BeTrue();
        sut.CanDelete.Should().BeTrue();
        sut.Positions.Should().HaveCount(2);
        var sup = sut.Positions.Single(p => p.Id == _pos1Id);
        sup.DepartmentName.Should().Be("Producción");
        sup.EmployeeCount.Should().Be(1);

        sut.SearchText = "producción";
        sut.Positions.Should().ContainSingle().Which.Id.Should().Be(_pos1Id);
    }

    [Fact]
    public async Task AddEditAndDeletePositionCommands_SendExpectedCommands()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreatePositionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _mediatorMock.Setup(m => m.Send(It.IsAny<UpdatePositionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Unit>.Success(Unit.Value));
        _mediatorMock.Setup(m => m.Send(It.IsAny<DeletePositionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

        _dialogMock
            .Setup(d => d.ShowDialog("PositionDetailDialog", It.IsAny<IDialogParameters?>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Name", "Gerente" },
                        { "Description", "Desc" },
                        { "BaseSalary", 25000m },
                        { "IsCritical", true }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(40);

        sut.AddPositionCommand.Execute(null);
        sut.EditPositionCommand.Execute(sut.Positions.First(p => p.Id == _pos1Id));
        sut.DeletePositionCommand.Execute(sut.Positions.First(p => p.Id == _pos2Id));
        await Task.Delay(50);

        _mediatorMock.Verify(m => m.Send(It.Is<CreatePositionCommand>(c => c.Name == "Gerente" && c.IsCritical), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<UpdatePositionCommand>(c => c.Id == _pos1Id), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<DeletePositionCommand>(c => c.Id == _pos2Id), It.IsAny<CancellationToken>()), Times.Once);
    }
}
