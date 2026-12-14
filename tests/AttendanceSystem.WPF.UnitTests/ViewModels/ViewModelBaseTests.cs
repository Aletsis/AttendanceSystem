using AttendanceSystem.WPF.ViewModels;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class ViewModelBaseTests
{
    private sealed class TestViewModel : ViewModelBase
    {
        public void TriggerSetBusy(bool isBusy, string message = "Cargando...") => SetBusy(isBusy, message);
    }

    [Fact]
    public void Defaults_AreExpected()
    {
        var sut = new TestViewModel();

        sut.IsBusy.Should().BeFalse();
        sut.BusyMessage.Should().Be("Cargando...");
        sut.KeepAlive.Should().BeFalse();
    }

    [Fact]
    public void SetBusy_UpdatesPropertiesAndRaisesPropertyChanged()
    {
        var sut = new TestViewModel();
        var changed = new List<string?>();
        sut.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        sut.TriggerSetBusy(true, "Guardando...");

        sut.IsBusy.Should().BeTrue();
        sut.BusyMessage.Should().Be("Guardando...");
        changed.Should().Contain(nameof(ViewModelBase.IsBusy));
        changed.Should().Contain(nameof(ViewModelBase.BusyMessage));
    }
}
