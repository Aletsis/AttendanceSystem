using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Employees;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ExternalEmployeeDetailViewModelTests
{
    [Fact]
    public async Task OnDialogOpened_LoadsOnlyExternalBranchesAndSavesTrimmedValues()
    {
        var extBranchId = Guid.NewGuid();
        var intBranchId = Guid.NewGuid();

        var mediatorMock = new Mock<IMediator>();
        var messageMock = new Mock<IMessageService>();
        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new[]
            {
                new BranchDto(intBranchId, "I1", "Interna", null, false, null),
                new BranchDto(extBranchId, "E1", "Externa", null, true, "ext.local")
            }));

        var sut = new ExternalEmployeeDetailViewModel(mediatorMock.Object, messageMock.Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters());
        await Task.Delay(40);

        sut.ExternalBranches.Should().ContainSingle().Which.Id.Should().Be(extBranchId);
        sut.ExternalBranches[0].DisplayName.Should().Be("[E1] Externa");
        sut.SelectedBranch!.Id.Should().Be(extBranchId);
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.EmployeeNumber = " 9001 ";
        sut.FirstName = " Carlos ";
        sut.LastName = " Ruiz ";
        sut.SaveCommand.CanExecute(null).Should().BeTrue();
        sut.SaveCommand.Execute(null);

        var result = getResult()!;
        result.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<string>("EmployeeNumber").Should().Be("9001");
        result.Parameters.GetValue<string>("FirstName").Should().Be("Carlos");
        result.Parameters.GetValue<string>("LastName").Should().Be("Ruiz");
        result.Parameters.GetValue<Guid>("BranchId").Should().Be(extBranchId);
    }

    [Fact]
    public async Task EditMode_PopulatesFieldsAndReturnsIdOnSave()
    {
        var extBranchId = Guid.NewGuid();
        var empId = Guid.NewGuid();

        var mediatorMock = new Mock<IMediator>();
        mediatorMock
            .Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new[]
            {
                new BranchDto(extBranchId, "E1", "Externa", null, true, null)
            }));

        var sut = new ExternalEmployeeDetailViewModel(mediatorMock.Object, new Mock<IMessageService>().Object);
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters
        {
            { "Id", empId },
            { "BranchId", extBranchId },
            { "EmployeeNumber", "E100" },
            { "FirstName", "Luis" },
            { "LastName", "Gomez" },
            { "Status", EmployeeStatus.Vacaciones },
            { "FingerprintCount", 2 }
        });
        await Task.Delay(40);

        sut.IsEditMode.Should().BeTrue();
        sut.Title.Should().Be("Editar Empleado Externo");
        sut.FingerprintCount.Should().Be(2);

        sut.SaveCommand.Execute(null);
        getResult()!.Parameters.GetValue<Guid>("Id").Should().Be(empId);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }
}
