using System.Reflection;
using System.Text;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Backup.Commands;
using AttendanceSystem.Application.Features.Backup.Queries;
using AttendanceSystem.Application.Features.Configuration.Queries.GetSystemConfiguration;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class BackupPageCoverageTests : BlazorTestBase
{
    private readonly Mock<IDialogService> _dialogMock = new();

    public BackupPageCoverageTests()
    {
        Services.AddSingleton(_dialogMock.Object);
    }

    private static IDialogReference MockDialogRef(DialogResult result)
    {
        var r = new Mock<IDialogReference>();
        r.Setup(x => x.Result).Returns(Task.FromResult<DialogResult?>(result));
        return r.Object;
    }

    private static Task InvokePrivateAsync(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        return (Task)method.Invoke(instance, args)!;
    }

    private static void InvokePrivateVoid(object instance, string methodName, params object?[] args)
    {
        var method = instance.GetType().GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .First(m => m.Name == methodName && m.GetParameters().Length == args.Length);
        method.Invoke(instance, args);
    }

    [Fact]
    public async Task BackupPage_CreateRestoreDeleteUploadDirectoryAndFolderPicker_CoversAllBranches()
    {
        var backups = new List<BackupDto>
        {
            new() { FileName = "full_2026.bak", FilePath = "/tmp/full_2026.bak", BackupType = "Full", SizeInBytes = 2_500_000, CreatedAt = DateTime.Now, Description = "Daily" },
            new() { FileName = "snap_2026.bak", FilePath = "/tmp/snap_2026.bak", BackupType = BackupDto.SafetySnapshotType, SizeInBytes = 512, CreatedAt = DateTime.Now },
            new() { FileName = "db_2026.bak", FilePath = "/tmp/db_2026.bak", BackupType = "DatabaseOnly", SizeInBytes = 1024 * 1024 * 1024L, CreatedAt = DateTime.Now }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetBackupsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(backups);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDatabaseConnectionInfoQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DatabaseConnectionInfoDto { Username = "postgres", Port = 5432 });
        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<SystemConfigurationDto>.Success(new SystemConfigurationDto { BackupDirectory = "/backups" }));

        var cut = RenderComponent<Backup>();
        cut.Markup.Should().Contain("full_2026.bak");
        cut.Markup.Should().Contain("snap_2026.bak");

        // Folder picker
        _dialogMock.Setup(d => d.ShowAsync<FolderPickerDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok("/new/backups")));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "OpenFolderPicker"));

        // SaveBackupDirectory: success, failure, exception, empty
        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateBackupDirectoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Success("/new/backups"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveBackupDirectory"));

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateBackupDirectoryCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Failure("denied"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveBackupDirectory"));

        MediatorMock.Setup(m => m.Send(It.IsAny<UpdateBackupDirectoryCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("IO err"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveBackupDirectory"));

        typeof(Backup).GetField("_backupDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(cut.Instance, "");
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "SaveBackupDirectory"));

        // CreateFullBackup: success, failure, exception
        MediatorMock.Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = true, BackupFilePath = "/backups/new.bak" });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateFullBackup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateDatabaseBackup"));

        MediatorMock.Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = false, Message = "disk full" });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateFullBackup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateDatabaseBackup"));

        MediatorMock.Setup(m => m.Send(It.IsAny<CreateBackupCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("boom"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateFullBackup"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CreateDatabaseBackup"));

        // RestoreBackup: success with progress callbacks, failure, exception
        _dialogMock.Setup(d => d.ShowAsync<ConfirmationDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>()))
            .ReturnsAsync(MockDialogRef(DialogResult.Ok(true)));
        MediatorMock.Setup(m => m.Send(It.IsAny<RestoreBackupCommand>(), It.IsAny<CancellationToken>()))
            .Returns((RestoreBackupCommand cmd, CancellationToken _) =>
            {
                cmd.Progress?.Report(new RestoreProgressReport(RestoreStage.PreparingDatabase, "Preparando", "DROP SCHEMA", false, DateTime.Now, 30));
                cmd.Progress?.Report(new RestoreProgressReport(RestoreStage.ExecutingPgRestore, "Restaurando", "WARN", true, DateTime.Now, 60));
                return Task.FromResult(new RestoreResultDto { Success = true, Message = "OK" });
            });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "RestoreBackup", backups[0]));
        cut.Render();
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "CopyLogsToClipboard"));
        await cut.InvokeAsync(() => InvokePrivateVoid(cut.Instance, "ClearLogs"));

        // Restore failure
        MediatorMock.Setup(m => m.Send(It.IsAny<RestoreBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RestoreResultDto { Success = false, Message = "pg_restore failed" });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "RestoreBackup", backups[0]));

        // Restore exception
        MediatorMock.Setup(m => m.Send(It.IsAny<RestoreBackupCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("restore crash"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "RestoreBackup", backups[0]));

        // DeleteBackup: success, failure, exception
        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteBackup", backups[0]));

        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteBackup", backups[0]));

        MediatorMock.Setup(m => m.Send(It.IsAny<DeleteBackupCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("locked"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "DeleteBackup", backups[0]));

        // DownloadBackup
        await cut.InvokeAsync(() => InvokePrivateVoid(cut.Instance, "DownloadBackup", backups[0]));

        // UploadBackupFile: null, success, failure, exception
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadBackupFile", new object?[] { null }));

        var fileMock = new Mock<IBrowserFile>();
        fileMock.Setup(f => f.Name).Returns("uploaded.bak");
        fileMock.Setup(f => f.OpenReadStream(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(() => new MemoryStream(Encoding.UTF8.GetBytes("bak")));

        MediatorMock.Setup(m => m.Send(It.IsAny<UploadBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = true, Message = "Uploaded" });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadBackupFile", fileMock.Object));

        MediatorMock.Setup(m => m.Send(It.IsAny<UploadBackupCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BackupResultDto { Success = false, Message = "Bad file" });
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadBackupFile", fileMock.Object));

        MediatorMock.Setup(m => m.Send(It.IsAny<UploadBackupCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Stream error"));
        await cut.InvokeAsync(() => InvokePrivateAsync(cut.Instance, "UploadBackupFile", fileMock.Object));
    }

    [Fact]
    public void BackupPage_HandlesInitializationErrorsGracefully()
    {
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBackupsQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("backups err"));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetSystemConfigurationQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("cfg err"));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetDatabaseConnectionInfoQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("db err"));

        var cut = RenderComponent<Backup>();
        cut.Markup.Should().Contain("No hay respaldos disponibles");
    }
}
