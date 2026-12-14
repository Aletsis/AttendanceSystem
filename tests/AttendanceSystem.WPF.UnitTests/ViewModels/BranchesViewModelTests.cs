using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Authorization;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Commands.CreateBranch;
using AttendanceSystem.Application.Features.Branches.Commands.DeleteBranch;
using AttendanceSystem.Application.Features.Branches.Commands.UpdateBranch;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Branches;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class BranchesViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IImportService> _importMock = new();
    private readonly Mock<IReportExportService> _exportMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly Guid _branch1Id = Guid.NewGuid();
    private readonly Guid _branch2Id = Guid.NewGuid();

    public BranchesViewModelTests()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.BranchesManage)).Returns(true);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new[]
            {
                new BranchDto(_branch1Id, "S01", "Matriz", "Av. Principal 100", false, null),
                new BranchDto(_branch2Id, "S02", "Norte", "Calle Norte 20", true, "host.local")
            }));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(new[]
            {
                new EmployeeDto { Id = "E1", BranchId = _branch1Id },
                new EmployeeDto { Id = "E2", BranchId = _branch1Id }
            }));
    }

    private BranchesViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _importMock.Object,
        _exportMock.Object,
        _dialogMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadBranches_PopulatesCountsAndFiltersBySearchText()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.CanManage.Should().BeTrue();
        sut.Branches.Should().HaveCount(2);
        sut.Branches.Single(b => b.Id == _branch1Id).EmployeeCount.Should().Be(2);
        sut.Branches.Single(b => b.Id == _branch2Id).EmployeeCount.Should().Be(0);

        sut.SearchText = "norte";
        sut.Branches.Should().ContainSingle().Which.Code.Should().Be("S02");

        sut.SearchText = string.Empty;
        sut.Branches.Should().HaveCount(2);
    }

    [Fact]
    public async Task AddBranchCommand_WhenDialogReturnsOk_SendsCreateCommand()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<CreateBranchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _dialogMock
            .Setup(d => d.ShowDialog("BranchDetailDialog", null, It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Code", "S03" },
                        { "Name", "Sur" },
                        { "Address", "Av. Sur" },
                        { "IsExternal", false },
                        { "ExternalHost", "" }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(40);

        sut.AddBranchCommand.Execute(null);
        await Task.Delay(40);

        _mediatorMock.Verify(
            m => m.Send(It.Is<CreateBranchCommand>(c => c.Code == "S03" && c.Name == "Sur"), It.IsAny<CancellationToken>()),
            Times.Once);
        _messageMock.Verify(m => m.ShowSuccessAsync(It.Is<string>(s => s.Contains("creada"))), Times.Once);
    }

    [Fact]
    public async Task EditBranchCommand_WithoutPermission_DoesNotOpenDialog()
    {
        _authMock.Setup(a => a.HasPermission(Permissions.BranchesManage)).Returns(false);
        var sut = CreateSut();
        await Task.Delay(40);

        sut.EditBranchCommand.Execute(sut.Branches.First());

        _dialogMock.Verify(d => d.ShowDialog(It.IsAny<string>(), It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()), Times.Never);
    }

    [Fact]
    public async Task EditBranchCommand_WithPermission_SendsUpdateCommand()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<UpdateBranchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Unit>.Success(Unit.Value));
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _dialogMock
            .Setup(d => d.ShowDialog("BranchDetailDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters?, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters
                    {
                        { "Code", "S01" },
                        { "Name", "Matriz Actualizada" },
                        { "Address", "Dir" },
                        { "IsExternal", false },
                        { "ExternalHost", "" }
                    }
                });
            });

        var sut = CreateSut();
        await Task.Delay(40);

        sut.EditBranchCommand.Execute(sut.Branches.First(b => b.Id == _branch1Id));
        await Task.Delay(40);

        _mediatorMock.Verify(
            m => m.Send(It.Is<UpdateBranchCommand>(c => c.Id == _branch1Id && c.Name == "Matriz Actualizada"), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task DeleteBranchCommand_WhenConfirmed_SendsDeleteCommand()
    {
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<DeleteBranchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        var sut = CreateSut();
        await Task.Delay(40);

        sut.DeleteBranchCommand.Execute(sut.Branches.First(b => b.Id == _branch2Id));
        await Task.Delay(40);

        _mediatorMock.Verify(
            m => m.Send(It.Is<DeleteBranchCommand>(c => c.Id == _branch2Id), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
