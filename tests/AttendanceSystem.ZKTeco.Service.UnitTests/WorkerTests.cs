using AttendanceSystem.ZKTeco.Adapters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.ZKTeco.Service.UnitTests;

public class WorkerTests
{
    private readonly Mock<ILogger<Worker>> _logger = new();
    private readonly Mock<IZKTecoSessionManager> _sessionManager = new();
    private readonly Mock<IHostApplicationLifetime> _lifetime = new();

    private Worker CreateWorker(int port = 5001)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["GrpcPort"] = port.ToString() })
            .Build();
        return new Worker(_logger.Object, config, _lifetime.Object, _sessionManager.Object);
    }

    [Fact]
    public async Task StartAndStopAsync_RegistersLifecycleCallbacks_AndClosesAllSessions()
    {
        using var stoppingCts = new CancellationTokenSource();
        using var stoppedCts = new CancellationTokenSource();
        _lifetime.SetupGet(l => l.ApplicationStopping).Returns(stoppingCts.Token);
        _lifetime.SetupGet(l => l.ApplicationStopped).Returns(stoppedCts.Token);
        _sessionManager.Setup(s => s.CloseAllSessionsAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        using var worker = CreateWorker(5005);
        await worker.StartAsync(CancellationToken.None);

        stoppingCts.Cancel();
        stoppedCts.Cancel();

        await worker.StopAsync(CancellationToken.None);

        _sessionManager.Verify(s => s.CloseAllSessionsAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StopAsync_SwallowsOperationCanceledException()
    {
        _lifetime.SetupGet(l => l.ApplicationStopping).Returns(CancellationToken.None);
        _lifetime.SetupGet(l => l.ApplicationStopped).Returns(CancellationToken.None);
        _sessionManager.Setup(s => s.CloseAllSessionsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        using var worker = CreateWorker();
        var act = () => worker.StopAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task StopAsync_SwallowsUnexpectedException()
    {
        _lifetime.SetupGet(l => l.ApplicationStopping).Returns(CancellationToken.None);
        _lifetime.SetupGet(l => l.ApplicationStopped).Returns(CancellationToken.None);
        _sessionManager.Setup(s => s.CloseAllSessionsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        using var worker = CreateWorker();
        var act = () => worker.StopAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }
}
