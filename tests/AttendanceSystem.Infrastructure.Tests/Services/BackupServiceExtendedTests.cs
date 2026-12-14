using System.IO.Compression;
using System.Text;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class BackupServiceExtendedTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _backupDir;
    private readonly string _binDir;
    private readonly Mock<ISystemConfigurationRepository> _configRepo = new();

    public BackupServiceExtendedTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"backup_ext_test_{Guid.NewGuid():N}");
        _backupDir = Path.Combine(_rootDir, "Backups");
        _binDir = Path.Combine(_rootDir, "bin");
        Directory.CreateDirectory(_backupDir);
        Directory.CreateDirectory(_binDir);

        var cfg = SystemConfiguration.CreateDefault();
        cfg.UpdateBackupDirectory(_backupDir);
        _configRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_rootDir))
                Directory.Delete(_rootDir, true);
        }
        catch { }
    }

    private BackupService CreateService(
        string? binPath = null,
        IRestoreStateService? restoreState = null,
        IBackgroundJobControlService? jobControl = null,
        int keepLast = 10)
    {
        var dict = new Dictionary<string, string?>
        {
            ["ConnectionStrings:AttendanceDb"] = "Host=127.0.0.1;Port=1;Database=test_db;Username=postgres;Password=secret;Timeout=1",
            ["Backup:DumpStallTimeoutSeconds"] = "60",
            ["Backup:RestoreStallTimeoutSeconds"] = "120",
            ["Backup:DrainTimeoutSeconds"] = "1",
            ["Backup:KeepLastNBackups"] = keepLast.ToString(),
            ["Backup:PostgresBinPath"] = binPath ?? _binDir
        };

        var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
        return new BackupService(
            config,
            NullLogger<BackupService>.Instance,
            _configRepo.Object,
            restoreState ?? new RestoreStateService(NullLogger<RestoreStateService>.Instance),
            jobControl);
    }

    private void WriteExecutableScript(string toolName, string bashBody)
    {
        var path = Path.Combine(_binDir, toolName);
        File.WriteAllText(path, "#!/bin/sh\n" + bashBody.Replace("\r\n", "\n"));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private void InstallPassingStubs()
    {
        // pg_dump: parse -f <file> and write dummy dump content
        WriteExecutableScript("pg_dump", """
            OUT=""
            while [ "$#" -gt 0 ]; do
              if [ "$1" = "-f" ]; then
                OUT="$2"
                shift 2
              else
                shift
              fi
            done
            echo "pg_dump progress" >&2
            echo "pg_dump stdout"
            if [ -n "$OUT" ]; then
              echo "PGDMP_STUB_CONTENT" > "$OUT"
            fi
            exit 0
            """);

        // pg_restore: -l outputs TOC; otherwise outputs dummy SQL
        WriteExecutableScript("pg_restore", """
            if [ "$1" = "-l" ]; then
              echo "; Archive TOC"
              echo "5; 2615 16384 SCHEMA - system_maintenance postgres"
              echo "221; 1259 16400 TABLE public Employees postgres"
              exit 0
            fi
            echo "pg_restore verbose line" >&2
            echo "SELECT 1;"
            exit 0
            """);

        // psql: consumes stdin and prints commit marker only if COMMIT; was sent
        WriteExecutableScript("psql", """
            INPUT=$(cat)
            echo "psql info line"
            if echo "$INPUT" | grep -q "COMMIT;"; then
              echo "attendance_restore_committed"
            fi
            exit 0
            """);
    }

    [Fact]
    public async Task CreateFullBackup_CreateDatabaseBackup_GetAvailable_Validate_AndGetPath()
    {
        if (OperatingSystem.IsWindows()) return;
        InstallPassingStubs();

        var sut = CreateService(keepLast: 2);

        // Full backup #1 and #2 (in rapid succession -> exercises duplicate timestamp suffix)
        var full1 = await sut.CreateFullBackupAsync("Respaldo Uno");
        full1.Success.Should().BeTrue(full1.Message);
        full1.BackupFilePath.Should().EndWith(".zip");

        var full2 = await sut.CreateFullBackupAsync("Respaldo Dos");
        full2.Success.Should().BeTrue(full2.Message);

        // Database-only backup #3 -> triggers pruning since keepLast=2
        var dbRes = await sut.CreateDatabaseBackupAsync("Solo BD");
        dbRes.Success.Should().BeTrue(dbRes.Message);
        dbRes.BackupFilePath.Should().EndWith(".backup");

        // GetAvailableBackupsAsync reads metadata.json from zip and lists remaining backups
        var available = (await sut.GetAvailableBackupsAsync()).ToList();
        available.Should().NotBeEmpty();

        // ValidateBackupAsync on zip and .backup and nonexistent
        (await sut.ValidateBackupAsync(dbRes.BackupFilePath!)).Should().BeTrue();
        (await sut.ValidateBackupAsync(Path.Combine(_backupDir, "missing.backup"))).Should().BeFalse();

        // GetBackupFilePathAsync
        (await sut.GetBackupFilePathAsync(Path.GetFileName(dbRes.BackupFilePath!))).Should().Be(dbRes.BackupFilePath);
        (await sut.GetBackupFilePathAsync("")).Should().BeNull();
        (await sut.GetBackupFilePathAsync("no_such_file.backup")).Should().BeNull();
    }

    [Fact]
    public async Task UploadBackupAsync_CoversValidBackup_ValidZip_InvalidZip_AndDisallowedExtension()
    {
        if (OperatingSystem.IsWindows()) return;
        InstallPassingStubs();
        var sut = CreateService();

        // Disallowed extension
        using (var txt = new MemoryStream(Encoding.UTF8.GetBytes("hi")))
        {
            var r = await sut.UploadBackupAsync("notes.txt", txt);
            r.Success.Should().BeFalse();
            r.Message.Should().Contain("no permitida");
        }

        // Valid .backup
        using (var bak = new MemoryStream(Encoding.UTF8.GetBytes("PGDMP_DATA")))
        {
            var r = await sut.UploadBackupAsync("uploaded_ok.backup", bak);
            r.Success.Should().BeTrue(r.Message);
            File.Exists(r.BackupFilePath).Should().BeTrue();
        }

        // Valid .zip containing database.backup
        using (var zipStream = new MemoryStream())
        {
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var w = new StreamWriter(archive.CreateEntry("database.backup").Open());
                w.Write("PGDMP_ZIP_DATA");
            }
            zipStream.Position = 0;

            var r = await sut.UploadBackupAsync("uploaded_full.zip", zipStream);
            r.Success.Should().BeTrue(r.Message);
            (await sut.ValidateBackupAsync(r.BackupFilePath!)).Should().BeTrue();
        }

        // Corrupt .zip
        using (var badZip = new MemoryStream(Encoding.UTF8.GetBytes("not-a-zip")))
        {
            var r = await sut.UploadBackupAsync("corrupt.zip", badZip);
            r.Success.Should().BeFalse();
            r.Message.Should().Contain("dañado");
        }
    }

    [Theory]
    [InlineData("ERROR: canceling statement due to lock timeout", "bloqueo en tabla")]
    [InlineData("FATAL: password authentication failed for user", "autenticación")]
    [InlineData("could not connect to server: Connection refused", "No se pudo conectar")]
    [InlineData("write failed: No space left on device", "Espacio en disco insuficiente")]
    [InlineData("permission denied for relation users", "Permiso denegado")]
    [InlineData("cannot drop table x because other objects depend on it; use DROP ... CASCADE", "Conflicto de dependencias")]
    [InlineData("", "código de salida")]
    [InlineData("some other error", "some other error")]
    public async Task CreateDatabaseBackupAsync_DiagnosesPgDumpErrors(string stderr, string expectedDiagnosis)
    {
        if (OperatingSystem.IsWindows()) return;
        WriteExecutableScript("pg_dump", $"echo \"{stderr}\" >&2\nexit 1\n");
        WriteExecutableScript("pg_restore", "exit 0\n");

        var sut = CreateService();
        var res = await sut.CreateDatabaseBackupAsync();

        res.Success.Should().BeFalse();
        res.Message.Should().Contain(expectedDiagnosis);
    }

    [Fact]
    public async Task CreateDatabaseBackupAsync_HandlesMissingOutput_InvalidArchive_AndCancellation()
    {
        if (OperatingSystem.IsWindows()) return;

        // 1. pg_dump exits 0 without writing file
        WriteExecutableScript("pg_dump", "exit 0\n");
        WriteExecutableScript("pg_restore", "exit 0\n");
        var resNoFile = await CreateService().CreateDatabaseBackupAsync();
        resNoFile.Success.Should().BeFalse();
        resNoFile.Message.Should().Contain("no se generó");

        // 2. pg_dump writes file, but pg_restore -l fails validation
        InstallPassingStubs();
        WriteExecutableScript("pg_restore", "echo 'invalid archive' >&2\nexit 1\n");
        var resInvalid = await CreateService().CreateDatabaseBackupAsync();
        resInvalid.Success.Should().BeFalse();
        resInvalid.Message.Should().Contain("no es válido");

        // 3. Cancellation kills running pg_dump
        WriteExecutableScript("pg_dump", "sleep 10\nexit 0\n");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        var resCancel = await CreateService().CreateDatabaseBackupAsync(cancellationToken: cts.Token);
        resCancel.Success.Should().BeFalse();
        resCancel.Message.Should().Contain("cancelada");
    }

    [Fact]
    public async Task RestoreBackupAsync_ExecutesFullAtomicRestoreAndRollbackFlow_WithStubTools()
    {
        if (OperatingSystem.IsWindows()) return;
        InstallPassingStubs();

        var jobControl = new Mock<IBackgroundJobControlService>();
        var sut = CreateService(jobControl: jobControl.Object);

        // Create a zip backup first
        var created = await sut.CreateFullBackupAsync("For restore test");
        created.Success.Should().BeTrue();

        var reports = new List<RestoreProgressReport>();
        var progress = new Progress<RestoreProgressReport>(r => reports.Add(r));

        // Restore runs pg_restore | psql (succeeds with commit marker), then post-restore DB check fails (no real Postgres on port 1),
        // which triggers automatic rollback to safety snapshot (succeeds with stub psql), releasing lock and resuming jobs!
        var restoreRes = await sut.RestoreBackupAsync(created.BackupFilePath!, progress);

        restoreRes.Success.Should().BeFalse();
        restoreRes.Message.Should().Contain("revertida exitosamente");
        jobControl.Verify(j => j.PauseBackgroundJobsAsync(It.IsAny<CancellationToken>()), Times.Once);
        jobControl.Verify(j => j.ResumeBackgroundJobsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RestoreBackupAsync_HandlesPgRestoreFailure_AndPsqlFailure()
    {
        if (OperatingSystem.IsWindows()) return;
        InstallPassingStubs();

        var sut = CreateService();
        var created = await sut.CreateDatabaseBackupAsync();
        created.Success.Should().BeTrue();

        // 1. pg_restore fails on -f - (but succeeds on -l)
        WriteExecutableScript("pg_restore", """
            if [ "$1" = "-l" ]; then
              echo "221; 1259 16400 TABLE public Employees postgres"
              exit 0
            fi
            echo "error: corrupt block" >&2
            exit 1
            """);
        var resPgRestoreFail = await sut.RestoreBackupAsync(created.BackupFilePath!);
        resPgRestoreFail.Success.Should().BeFalse();
        resPgRestoreFail.Message.Should().Contain("pg_restore falló");

        // 2. pg_restore succeeds, psql fails with SQL error
        InstallPassingStubs();
        WriteExecutableScript("psql", """
            cat > /dev/null
            echo "ERROR: syntax error at or near X" >&2
            exit 3
            """);
        var resPsqlFail = await sut.RestoreBackupAsync(created.BackupFilePath!);
        resPsqlFail.Success.Should().BeFalse();
        resPsqlFail.Message.Should().Contain("psql falló");
    }

    [Fact]
    public void Constructor_ThrowsWhenConnectionStringMissing()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var act = () => new BackupService(emptyConfig, NullLogger<BackupService>.Instance, _configRepo.Object);
        act.Should().Throw<InvalidOperationException>();
    }
}
