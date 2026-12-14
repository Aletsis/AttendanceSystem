using AttendanceSystem.ZKTeco.Adapters;
using AttendanceSystem.ZKTeco.Realtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AttendanceSystem.ZKTeco.UnitTests.Adapters;

public class ZKTecoSessionManagerTests
{
    private readonly Mock<IZKTecoClientFactory> _factory = new();
    private readonly ZKTecoRealtimeChannel _channel;
    private readonly ZKTecoSessionManager _manager;

    public ZKTecoSessionManagerTests()
    {
        _channel = new ZKTecoRealtimeChannel(
            Options.Create(new ZKTecoRealtimeOptions { ChannelCapacity = 16 }),
            NullLogger<ZKTecoRealtimeChannel>.Instance);
        _manager = new ZKTecoSessionManager(
            _factory.Object,
            _channel,
            Options.Create(new ZKTecoRealtimeOptions
            {
                HeartbeatInterval = TimeSpan.FromMilliseconds(50),
                ReconnectDelays = [TimeSpan.FromMilliseconds(20)]
            }),
            NullLoggerFactory.Instance,
            NullLogger<ZKTecoSessionManager>.Instance);
    }

    private static Mock<IZKTecoClient> CreateClientMock(bool connectOk = true)
    {
        var mock = new Mock<IZKTecoClient>();
        mock.Setup(c => c.ConnectAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(connectOk);
        mock.Setup(c => c.DisconnectAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        mock.Setup(c => c.EnableRealtimeEventsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        mock.Setup(c => c.GetDeviceTimeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(DateTime.Now);
        return mock;
    }

    [Fact]
    public async Task Connect_Get_Lease_AndDisconnect_Lifecycle()
    {
        var client = CreateClientMock();
        _factory.Setup(f => f.Create()).Returns(client.Object);

        var connected = await _manager.ConnectSessionAsync("s1", "192.168.1.10", 4370);
        connected.Should().BeSameAs(client.Object);

        var fetched = await _manager.GetSessionAsync("s1");
        fetched.Should().BeSameAs(client.Object);

        await using (var lease = await _manager.AcquireSessionLeaseAsync("s1"))
        {
            lease.SessionId.Should().Be("s1");
            lease.Client.Should().BeSameAs(client.Object);
        }

        (await _manager.DisconnectSessionAsync("s1")).Should().BeTrue();
        (await _manager.DisconnectSessionAsync("s1")).Should().BeFalse();

        client.Verify(c => c.DisconnectAsync(It.IsAny<CancellationToken>()), Times.Once);
        client.Verify(c => c.Dispose(), Times.Once);

        await _manager.DisposeAsync();
    }

    [Fact]
    public async Task ConnectSession_ReplacesExistingSession_AndHandlesConnectFailure()
    {
        var c1 = CreateClientMock(true);
        var c2 = CreateClientMock(true);
        var c3 = CreateClientMock(false);
        _factory.SetupSequence(f => f.Create())
            .Returns(c1.Object)
            .Returns(c2.Object)
            .Returns(c3.Object);

        await _manager.ConnectSessionAsync("s1", "192.168.1.10", 4370);
        await _manager.ConnectSessionAsync("s1", "192.168.1.10", 4370);
        c1.Verify(c => c.Dispose(), Times.Once);

        await FluentActions.Invoking(() => _manager.ConnectSessionAsync("s2", "192.168.1.20", 4370))
            .Should().ThrowAsync<InvalidOperationException>();
        c3.Verify(c => c.Dispose(), Times.Once);

        await _manager.DisposeAsync();
    }

    [Fact]
    public async Task GetSessionAndAcquireLease_ThrowWhenMissingOrDisposed()
    {
        await FluentActions.Invoking(() => _manager.GetSessionAsync("missing"))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Invoking(() => _manager.AcquireSessionLeaseAsync("missing"))
            .Should().ThrowAsync<InvalidOperationException>();

        await _manager.DisposeAsync();
        await _manager.DisposeAsync(); // idempotent

        await FluentActions.Invoking(() => _manager.ConnectSessionAsync("s1", "1.2.3.4", 4370))
            .Should().ThrowAsync<ObjectDisposedException>();
        await FluentActions.Invoking(() => _manager.GetSessionAsync("s1"))
            .Should().ThrowAsync<ObjectDisposedException>();
        await FluentActions.Invoking(() => _manager.AcquireSessionLeaseAsync("s1"))
            .Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task CloseAllSessionsAsync_ClosesActiveAndHandlesDisconnectExceptions()
    {
        var c1 = CreateClientMock(true);
        c1.Setup(c => c.DisconnectAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("err"));
        _factory.Setup(f => f.Create()).Returns(c1.Object);

        await _manager.ConnectSessionAsync("s1", "192.168.1.10", 4370);
        await _manager.CloseAllSessionsAsync();

        c1.Verify(c => c.Dispose(), Times.Once);
        await _manager.DisposeAsync();
    }
}
