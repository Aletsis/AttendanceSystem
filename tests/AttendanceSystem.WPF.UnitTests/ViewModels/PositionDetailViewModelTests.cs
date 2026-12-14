using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Positions;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class PositionDetailViewModelTests
{
    [Fact]
    public void NewAndEditMode_ValidatesNameAndPreservesIsCritical()
    {
        var sut = new PositionDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.Title.Should().Be("Nuevo Puesto");
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        var id = Guid.NewGuid();
        sut.OnDialogOpened(new DialogParameters
        {
            { "PositionId", id },
            { "Name", "Jefe de Turno" },
            { "Description", "Crítico" },
            { "BaseSalary", 18000m },
            { "IsCritical", true }
        });

        sut.Title.Should().Be("Editar Puesto");
        sut.IsCritical.Should().BeTrue();
        sut.SaveCommand.CanExecute(null).Should().BeTrue();

        sut.SaveCommand.Execute(null);
        var result = getResult();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<Guid>("PositionId").Should().Be(id);
        result.Parameters.GetValue<bool>("IsCritical").Should().BeTrue();
        result.Parameters.GetValue<decimal>("BaseSalary").Should().Be(18000m);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }
}
