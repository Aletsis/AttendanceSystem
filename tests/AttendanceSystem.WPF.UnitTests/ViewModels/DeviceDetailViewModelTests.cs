using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.UnitTests.TestHelpers;
using AttendanceSystem.WPF.ViewModels.Devices;
using FluentAssertions;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class DeviceDetailViewModelTests
{
    [Fact]
    public void NewMode_ValidatesRequiredFieldsAndSupportsRealtimeOnlyForZKTecoSdk()
    {
        var sut = new DeviceDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.Title.Should().Be("Nuevo Dispositivo");
        sut.Port.Should().Be(4370);
        sut.SupportsRealtime.Should().BeTrue();
        sut.SaveCommand.CanExecute(null).Should().BeFalse();

        sut.Name = "Reloj 1";
        sut.IpAddress = "192.168.1.50";
        sut.RealtimeEnabled = true;
        sut.SelectedDownloadMethod = DeviceDownloadMethod.Adms;
        sut.SupportsRealtime.Should().BeFalse();
        sut.SaveCommand.CanExecute(null).Should().BeTrue();

        sut.SaveCommand.Execute(null);
        var result = getResult()!;
        result.Result.Should().Be(ButtonResult.OK);
        result.Parameters.GetValue<bool>("RealtimeEnabled").Should().BeFalse();
    }

    [Fact]
    public void EditMode_LoadsCustomTimeZoneAndPreservesDeviceId()
    {
        var sut = new DeviceDetailViewModel();
        var getResult = DialogTestHelper.AttachCloseListener(sut);

        sut.OnDialogOpened(new DialogParameters
        {
            { "DeviceId", "dev-123" },
            { "Name", "Entrada" },
            { "IpAddress", "10.0.0.2" },
            { "Port", 4371 },
            { "Location", "Norte" },
            { "Brand", DeviceBrand.ZKTeco },
            { "DownloadMethod", DeviceDownloadMethod.Sdk },
            { "SerialNumber", "SN99" },
            { "ShouldClearAfterDownload", true },
            { "RealtimeEnabled", true },
            { "TimeZoneId", "Custom/Zone" }
        });

        sut.Title.Should().Be("Editar Dispositivo");
        sut.TimeZoneId.Should().Be("Custom/Zone");
        sut.TimeZones.Should().Contain(z => z.Id == "Custom/Zone");

        sut.SaveCommand.Execute(null);
        getResult()!.Parameters.GetValue<string>("DeviceId").Should().Be("dev-123");
        getResult()!.Parameters.GetValue<bool>("RealtimeEnabled").Should().BeTrue();

        sut.CancelCommand.Execute(null);
        getResult()!.Result.Should().Be(ButtonResult.Cancel);
    }
}
