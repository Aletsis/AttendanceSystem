using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Configuration.Commands.UpdateSystemConfiguration;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Settings;
using FluentAssertions;
using MediatR;
using Moq;
using Prism.Dialogs;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class SettingsViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDialogService> _dialogMock = new();

    private static SystemConfigurationDto SampleConfig() => new(
        CompanyName: "Mi Empresa",
        CompanyLogo: new byte[] { 1, 2, 3 },
        LateToleranceMinutes: TimeSpan.FromMinutes(10),
        StandardWorkHours: TimeSpan.FromHours(7.5),
        AutoClearDevicesAfterDownload: false,
        IsAutoDownloadEnabled: true,
        AutoDownloadTime: new TimeSpan(22, 0, 0),
        AutoDownloadOnlyToday: true,
        AdmsPort: 5005,
        BackupDirectory: "Backups",
        BackupTimeoutMinutes: 15,
        WorkPeriodMode: WorkPeriodMode.Weekly,
        WeeklyStartDay: DayOfWeek.Monday,
        FortnightFirstDay: 1,
        FortnightSecondDay: 16,
        MonthlyStartDay: 1,
        AreAlertsEnabled: false,
        AbsenceAlertEmails: null,
        LateAlertEmails: null,
        SystemFailureAlertEmails: null,
        SmtpHost: "smtp.local",
        SmtpPort: 587,
        SmtpUser: null,
        SmtpPassword: null,
        SmtpEnableSsl: true,
        IsAutoBackupEnabled: false,
        AutoBackupTime: new TimeSpan(2, 0, 0),
        IsAutoReportEnabled: false,
        AutoReportTime: new TimeSpan(9, 0, 0),
        AutoReportEmails: null,
        AutoReportForToday: false,
        IsCloudSyncEnabled: false,
        CloudDbConnectionString: null,
        LunchWindowStart: new TimeSpan(13, 0, 0),
        LunchWindowEnd: new TimeSpan(16, 0, 0),
        PaidLunchMinutes: 30,
        NightLunchWindowStart: new TimeSpan(23, 0, 0),
        NightLunchWindowEnd: new TimeSpan(4, 0, 0),
        LunchWindowEnabled: true,
        DoubleTapMinutes: 15);

    [Fact]
    public async Task LoadSettings_PopulatesAllFieldsAndRemoveLogoClearsLogo()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(SampleConfig()));

        var sut = new SettingsViewModel(_navMock.Object, _messageMock.Object, _mediatorMock.Object, _dialogMock.Object);
        await Task.Delay(50);

        sut.CompanyName.Should().Be("Mi Empresa");
        sut.HasLogo.Should().BeTrue();
        sut.ToleranceMinutes.Should().Be(10);
        sut.StandardWorkHours.Should().Be(7.5);

        sut.RemoveLogoCommand.Execute(null);
        sut.HasLogo.Should().BeFalse();
        sut.CompanyLogo.Should().BeNull();
    }

    [Fact]
    public async Task SaveSettings_WhenCalculationSettingChanges_PromptsEffectiveDateAndSaves()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(SampleConfig()));
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<Guid>.Success(Guid.NewGuid()));
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        _dialogMock
            .Setup(d => d.ShowDialog("EffectiveDateDialog", It.IsAny<IDialogParameters>(), It.IsAny<DialogCallback>()))
            .Callback<string, IDialogParameters, DialogCallback>((_, _, cb) =>
            {
                cb.Invoke(new DialogResult(ButtonResult.OK)
                {
                    Parameters = new DialogParameters { { "EffectiveDate", DateTime.Today } }
                });
            });

        var sut = new SettingsViewModel(_navMock.Object, _messageMock.Object, _mediatorMock.Object, _dialogMock.Object);
        await Task.Delay(50);

        sut.DoubleTapMinutes = 20; // Calculation setting changed
        sut.SaveSettingsCommand.Execute(null);
        await Task.Delay(50);

        _mediatorMock.Verify(
            m => m.Send(It.Is<UpdateSystemConfigurationCommand>(c => c.DoubleTapMinutes == 20 && c.RecalculateFrom == DateTime.Today), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SaveSettings_WhenConfigNotLoaded_ShowsErrorAndDoesNotSendCommand()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Failure("fail"));
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        var sut = new SettingsViewModel(_navMock.Object, _messageMock.Object, _mediatorMock.Object, _dialogMock.Object);
        await Task.Delay(40);

        sut.SaveSettingsCommand.Execute(null);
        await Task.Delay(30);

        _mediatorMock.Verify(m => m.Send(It.IsAny<UpdateSystemConfigurationCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
