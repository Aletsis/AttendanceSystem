using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Positions.Queries.GetPositions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Departments;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DepartmentDetailViewModelTests
{
    [Fact]
    public async Task OnDialogOpened_LoadsPositionsPreselectsAssignedAndReturnsSelectedIdsOnSave()
    {
        var pos1 = Guid.NewGuid();
        var pos2 = Guid.NewGuid();
        var deptId = Guid.NewGuid();

        var mediatorMock = new Mock<IMediator>();
        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetPositionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<PositionDto>>.Success(new[]
            {
                new PositionDto(pos2, "Desarrollador", null, 1000m, false),
                new PositionDto(pos1, "Analista", null, 900m, false)
            }));

        var sut = new DepartmentDetailViewModel(mediatorMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.OnDialogOpened(new DialogParameters
        {
            { "DepartmentId", deptId },
            { "Name", "TI" },
            { "Description", "Tecnología" },
            { "PositionIds", new List<Guid> { pos1 } }
        });
        await Task.Delay(40);

        sut.Title.Should().Be("Editar Departamento");
        sut.Positions.Select(p => p.Name).Should().Equal("Analista", "Desarrollador");
        sut.Positions.Single(p => p.Id == pos1).IsSelected.Should().BeTrue();
        sut.Positions.Single(p => p.Id == pos2).IsSelected.Should().BeFalse();

        sut.Positions.Single(p => p.Id == pos2).IsSelected = true;
        sut.SaveCommand.CanExecute(null).Should().BeTrue();
        sut.SaveCommand.Execute(null);

        var result = getResult();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<Guid>("DepartmentId").Should().Be(deptId);
        result.Parameters.GetValue<List<Guid>>("PositionIds").Should().BeEquivalentTo(new[] { pos1, pos2 });

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }
}
