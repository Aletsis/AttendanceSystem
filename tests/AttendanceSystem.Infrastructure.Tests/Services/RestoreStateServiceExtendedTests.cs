using AttendanceSystem.Application.Common;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class RestoreStateServiceExtendedTests
{
    [Fact]
    public async Task EnterStartupMaintenanceAsync_SetsFailedStateAndStartupOwner()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);

        await sut.EnterStartupMaintenanceAsync("Migration failed");

        sut.CurrentState.Should().Be(MaintenanceState.Failed);
        sut.CurrentOwner.Should().Be(RestoreStateService.StartupMaintenanceOwner);
        sut.CanWrite.Should().BeFalse();
        sut.IsRestoreInProgress.Should().BeTrue();
    }

    [Fact]
    public void EnterRestoreMode_AndExitRestoreMode_ToggleLegacyRestoreState()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);

        sut.EnterRestoreMode();
        sut.CurrentState.Should().Be(MaintenanceState.Restoring);
        sut.CurrentOwner.Should().Be("LegacyCaller");
        sut.CanWrite.Should().BeFalse();

        sut.ExitRestoreMode();
        sut.CurrentState.Should().Be(MaintenanceState.Normal);
        sut.CurrentOwner.Should().BeNull();
        sut.CanWrite.Should().BeTrue();
    }

    [Fact]
    public async Task LoadPersistedStateAsync_WithoutConnectionString_ReturnsNormal()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);
        var state = await sut.LoadPersistedStateAsync();
        state.Should().Be(MaintenanceState.Normal);
    }

    [Fact]
    public async Task DrainActiveWritersAsync_WhenTimeoutExpires_StopsWaitingWithWritersStillActive()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);
        using var writer = sut.RegisterActiveWriter();

        await sut.DrainActiveWritersAsync(TimeSpan.FromMilliseconds(80));

        sut.ActiveWritersCount.Should().Be(1);
    }

    [Fact]
    public void ActiveWriterToken_DisposedTwice_DecrementsOnlyOnce()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);
        using var w1 = sut.RegisterActiveWriter();
        var w2 = sut.RegisterActiveWriter();

        w2.Dispose();
        w2.Dispose();

        sut.ActiveWritersCount.Should().Be(1);
    }

    [Fact]
    public async Task ReleaseRestoreLockAsync_WithDifferentOwner_StillReleases()
    {
        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance);
        await sut.TryAcquireRestoreLockAsync("OwnerA", "Restore");

        await sut.ReleaseRestoreLockAsync("OwnerB", success: true);

        sut.CurrentState.Should().Be(MaintenanceState.Normal);
        sut.CurrentOwner.Should().BeNull();
    }

    [Fact]
    public async Task WithUnreachableConnectionString_HandlesDatabaseErrorsGracefully()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AttendanceDb"] = "Host=127.0.0.1;Port=1;Database=nonexistent;Username=nobody;Password=none;Timeout=1;Command Timeout=1",
                ["Maintenance:PollIntervalSeconds"] = "60"
            })
            .Build();

        using var sut = new RestoreStateService(NullLogger<RestoreStateService>.Instance, config);

        // LoadPersistedStateAsync catches Npgsql failure and returns Normal
        var loaded = await sut.LoadPersistedStateAsync();
        loaded.Should().Be(MaintenanceState.Normal);

        // TryAcquireRestoreLockAsync fails advisory lock against unreachable DB and rolls back state
        var acquired = await sut.TryAcquireRestoreLockAsync("Owner1", "Should fail safely");
        acquired.Should().BeFalse();
        sut.CurrentState.Should().Be(MaintenanceState.Normal);

        // EnterStartupMaintenanceAsync persists best-effort without throwing
        await sut.EnterStartupMaintenanceAsync("Simulated failure");
        sut.CurrentState.Should().Be(MaintenanceState.Failed);

        // TransitionStateAsync persists best-effort without throwing
        await sut.TransitionStateAsync(MaintenanceState.Validating, "Checking");
        sut.CurrentState.Should().Be(MaintenanceState.Validating);
    }
}
