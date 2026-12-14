using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Backup.Commands;
using AttendanceSystem.Application.Features.Backup.Queries;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.ViewModels.Backup;
using FluentAssertions;
using MediatR;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.ViewModels;

public class BackupViewModelTests
{
    private readonly Mock<IFrameNavigationService> _navMock = new();
    private readonly Mock<IMessageService> _messageMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IAuthenticationStateService> _authMock = new();

    private readonly BackupDto _backup1 = new()
    {
        FileName = "backup_1.zip",
        FilePath = "/backups/backup_1.zip",
        BackupType = "Full",
        SizeInBytes = 2048,
        CreatedAt = new DateTime(2026, 4, 1, 10, 0, 0)
    };

    public BackupViewModelTests()
    {
        _messageMock.Setup(m => m.ShowSuccessAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowErrorAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _messageMock.Setup(m => m.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);

        _mediatorMock
            .Setup(m => m.Send(It.IsAny<GetBackupsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BackupDto> { _backup1 });
    }

    private BackupViewModel CreateSut() => new(
        _navMock.Object,
        _messageMock.Object,
        _mediatorMock.Object,
        _authMock.Object);

    [Fact]
    public async Task LoadBackups_ComputesStats()
    {
        var sut = CreateSut();
        await Task.Delay(50);

        sut.TotalBackups.Should().Be(1);
        sut.UsedSpaceFormatted.Should().Be("2 KB");
        sut.LastBackupDate.Should().Be("01/04/2026 10:00");
    }

    [Fact]
    public async Task CreateRestoreAndDeleteBackupCommands_SendExpectedCommands()
    {
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = true, BackupFilePath = "/backups/new.zip" });
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<RestoreBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RestoreResultDto { Success = true });
        _mediatorMock
            .Setup(m => m.Send(It.IsAny<DeleteBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _authMock.Setup(a => a.LogoutAsync()).Returns(Task.CompletedTask);

        var sut = CreateSut();
        await Task.Delay(40);

        sut.BackupDescription = "Manual";
        sut.CreateFullBackupCommand.Execute(null);
        sut.CreateDatabaseBackupCommand.Execute(null);
        sut.DeleteBackupCommand.Execute(_backup1);
        sut.RestoreBackupCommand.Execute(_backup1);
        await Task.Delay(60);

        _mediatorMock.Verify(m => m.Send(It.Is<CreateBackupCommand>(c => c.BackupType == "Full"), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<CreateBackupCommand>(c => c.BackupType == "DatabaseOnly"), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<DeleteBackupCommand>(c => c.BackupFilePath == _backup1.FilePath), It.IsAny<CancellationToken>()), Times.Once);
        _mediatorMock.Verify(m => m.Send(It.Is<RestoreBackupCommand>(c => c.BackupFilePath == _backup1.FilePath), It.IsAny<CancellationToken>()), Times.Once);
        _authMock.Verify(a => a.LogoutAsync(), Times.Once);
        _navMock.Verify(n => n.ResetTo(FrameNavigationService.LoginViewName), Times.Once);
    }
}
