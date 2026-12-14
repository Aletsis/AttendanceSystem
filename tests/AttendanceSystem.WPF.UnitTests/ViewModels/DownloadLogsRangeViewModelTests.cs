using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DownloadLogsRangeViewModelTests
{
    [Fact]
    public void DownloadCommand_PassesSelectedDatesOrEmptyParameters()
    {
        var sut = new DownloadLogsRangeViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.Title.Should().Be("Descargar Registros");
        sut.CanCloseDialog().Should().BeTrue();

        var from = new DateTime(2026, 3, 1);
        var to = new DateTime(2026, 3, 10);
        sut.FromDate = from;
        sut.ToDate = to;

        sut.DownloadCommand.Execute(null);
        var result = getResult()!;
        result.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<DateTime>("FromDate").Should().Be(from);
        result.Parameters.GetValue<DateTime>("ToDate").Should().Be(to);

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }
}
