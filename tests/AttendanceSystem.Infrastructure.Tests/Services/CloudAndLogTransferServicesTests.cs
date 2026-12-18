using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class CloudAndLogTransferServicesTests
{
    private const string UnreachableConn = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1";

    private static SystemConfiguration CloudConfig(bool enabled, string? connStr)
    {
        var cfg = SystemConfiguration.CreateDefault();
        cfg.UpdateCloudSyncSettings(enabled, connStr);
        return cfg;
    }

    [Fact]
    public async Task CloudLogSyncService_CoversDisabledMissingConfigEmptyMarkAndConnectionFailures()
    {
        var cfgRepo = new Mock<ISystemConfigurationRepository>();
        var sender = new Mock<ISender>();
        var dsProvider = new Mock<ICloudDataSourceProvider>();
        dsProvider.Setup(p => p.GetDataSource(It.IsAny<string>())).Returns((string cs) => NpgsqlDataSource.Create(cs));

        var sut = new CloudLogSyncService(cfgRepo.Object, sender.Object, dsProvider.Object, NullLogger<CloudLogSyncService>.Instance);

        // Missing conn string
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, null));
        (await sut.FetchPendingLogsAsync("A01")).IsSuccess.Should().BeFalse();
        (await sut.MarkLogsAsDownloadedAsync(new[] { Guid.NewGuid() }, "A01")).IsSuccess.Should().BeFalse();

        // Empty list for MarkLogsAsDownloadedAsync succeeds immediately
        (await sut.MarkLogsAsDownloadedAsync(Array.Empty<Guid>(), "A01")).IsSuccess.Should().BeTrue();

        // Cloud sync disabled -> returns Success(0)
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(false, UnreachableConn));
        var disabledRes = await sut.SyncPendingLogsForBranchesAsync(new[] { "A01" });
        disabledRes.IsSuccess.Should().BeTrue();
        disabledRes.Value.Should().Be(0);

        // Cloud sync enabled with unreachable DB -> Fetch fails and Sync propagates Failure (never silently succeeds)
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, UnreachableConn));
        (await sut.FetchPendingLogsAsync("A01")).IsSuccess.Should().BeFalse();
        (await sut.MarkLogsAsDownloadedAsync(new[] { Guid.NewGuid() }, "A01")).IsSuccess.Should().BeFalse();
        var syncRes = await sut.SyncPendingLogsForBranchesAsync(new[] { "A01" });
        syncRes.IsSuccess.Should().BeFalse();
        syncRes.Error.Should().Contain("A01");

        // Config repo throws -> Sync returns Failure
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("cfg err"));
        (await sut.SyncPendingLogsForBranchesAsync(new[] { "A01" })).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task LogTransferService_CoversDisabledMissingConfigEmptyPendingAndUnreachableDb()
    {
        var cfgRepo = new Mock<ISystemConfigurationRepository>();
        var extRepo = new Mock<IExternalAttendanceLogRepository>();
        var uow = new Mock<IUnitOfWork>();
        var normalizer = new Mock<ITimeNormalizer>();
        var dsProvider = new Mock<ICloudDataSourceProvider>();
        dsProvider.Setup(p => p.GetDataSource(It.IsAny<string>())).Returns((string cs) => NpgsqlDataSource.Create(cs));

        var sut = new LogTransferService(cfgRepo.Object, extRepo.Object, uow.Object, normalizer.Object, dsProvider.Object, NullLogger<LogTransferService>.Instance);

        // TransferLogAsync: disabled
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(false, UnreachableConn));
        (await sut.TransferLogAsync("A01", "100", DateTime.UtcNow, 1, 0)).IsSuccess.Should().BeFalse();

        // TransferLogAsync: missing conn string
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, null));
        (await sut.TransferLogAsync("A01", "100", DateTime.UtcNow, 1, 0)).IsSuccess.Should().BeFalse();

        // TransferLogAsync: unreachable DB -> Failure
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, UnreachableConn));
        (await sut.TransferLogAsync("A01", "100", DateTime.UtcNow, 1, 0)).IsSuccess.Should().BeFalse();

        // TestConnectionAsync: missing conn string and unreachable DB
        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, null));
        (await sut.TestConnectionAsync()).IsSuccess.Should().BeFalse();
        (await sut.TestConnectionAsync(UnreachableConn)).IsSuccess.Should().BeFalse();

        // RetryPendingTransfersAsync: empty pending
        extRepo.Setup(r => r.GetPendingOrFailedLogsAsync(100, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<ExternalAttendanceLog>());
        (await sut.RetryPendingTransfersAsync()).Value.Should().Be(0);

        // RetryPendingTransfersAsync: pending logs with cloud disabled / missing conn / unreachable DB
        var log = ExternalAttendanceLog.Create("A01", "100", DateTime.UtcNow, 1, 0, "D1");
        extRepo.Setup(r => r.GetPendingOrFailedLogsAsync(100, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { log });

        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(false, UnreachableConn));
        (await sut.RetryPendingTransfersAsync()).Value.Should().Be(0);

        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, null));
        (await sut.RetryPendingTransfersAsync()).Value.Should().Be(0);

        cfgRepo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CloudConfig(true, UnreachableConn));
        (await sut.RetryPendingTransfersAsync()).IsSuccess.Should().BeFalse();
    }
}
