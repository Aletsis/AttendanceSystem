using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.ZKTeco.Adapters;
using AttendanceSystem.ZKTeco.Realtime;
using Microsoft.Extensions.DependencyInjection;

namespace AttendanceSystem.ZKTeco.Service.UnitTests;

public class ProgramTests
{
    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task BuildApplication_RegistersRequiredServicesAndEndpoints(string bindLocalOnly)
    {
        var tempLogs = Path.Combine(Path.GetTempPath(), $"zksvc_test_{Guid.NewGuid():N}");
        try
        {
            var args = new[]
            {
                "--ApiKey=test-api-key-123",
                "--GrpcPort=55001",
                $"--GrpcBindLocalOnly={bindLocalOnly}",
                "--ShutdownTimeoutSeconds=5"
            };

            await using var app = Program.BuildApplication(args, tempLogs);

            app.Services.GetRequiredService<IZKTecoClientFactory>().Should().NotBeNull();
            app.Services.GetRequiredService<ZKTecoRealtimeChannel>().Should().NotBeNull();
            app.Services.GetRequiredService<IZKTecoSessionManager>().Should().NotBeNull();
            app.Services.GetRequiredService<IDeviceDiscoveryService>().Should().NotBeNull();
        }
        finally
        {
            if (Directory.Exists(tempLogs))
                Directory.Delete(tempLogs, recursive: true);
        }
    }
}
