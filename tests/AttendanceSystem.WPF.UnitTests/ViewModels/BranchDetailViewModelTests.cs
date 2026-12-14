using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Branches;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class BranchDetailViewModelTests
{
    [Fact]
    public void NewMode_RequiresCodeAndNameAndReturnsParameters()
    {
        var sut = new BranchDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.Title.Should().Be("Nueva Sucursal");
        sut.IsEditMode.Should().BeFalse();
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Code = "S01";
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Name = "Matriz";
        sut.Address = "Av 1";
        sut.IsExternal = true;
        sut.ExternalHost = "10.0.0.1";
        sut.SaveCommand.CanExecute(null).Should().BeTrue();

        sut.SaveCommand.Execute(null);

        var result = getResult();
        result.Should().NotBeNull();
        result!.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<string>("Code").Should().Be("S01");
        result.Parameters.GetValue<string>("Name").Should().Be("Matriz");
        result.Parameters.GetValue<bool>("IsExternal").Should().BeTrue();
        result.Parameters.GetValue<string>("ExternalHost").Should().Be("10.0.0.1");
        result.Parameters.ContainsKey("BranchId").Should().BeFalse();
    }

    [Fact]
    public void EditMode_PopulatesFieldsAndIncludesBranchIdOnSave()
    {
        var id = Guid.NewGuid();
        var sut = new BranchDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters
        {
            { "BranchId", id },
            { "Code", "S02" },
            { "Name", "Norte" },
            { "Address", "Calle 2" },
            { "IsExternal", false },
            { "ExternalHost", "" }
        });

        sut.IsEditMode.Should().BeTrue();
        sut.Title.Should().Be("Editar Sucursal");
        sut.Code.Should().Be("S02");
        sut.Name.Should().Be("Norte");

        sut.SaveCommand.Execute(null);
        getResult()!.Parameters.GetValue<Guid>("BranchId").Should().Be(id);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
        sut.CanCloseDialog().Should().BeTrue();
    }
}
