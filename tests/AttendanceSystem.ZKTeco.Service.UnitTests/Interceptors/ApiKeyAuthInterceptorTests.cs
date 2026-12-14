using AttendanceSystem.ZKTeco.Service.Interceptors;
using AttendanceSystem.ZKTeco.Service.UnitTests.Helpers;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AttendanceSystem.ZKTeco.Service.UnitTests.Interceptors;

public class ApiKeyAuthInterceptorTests
{
    private readonly Mock<ILogger<ApiKeyAuthInterceptor>> _logger = new();

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void Constructor_ThrowsWhenApiKeyMissing()
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        var act = () => new ApiKeyAuthInterceptor(config, _logger.Object);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Clave de API no configurada*");
    }

    [Fact]
    public async Task Constructor_ReadsNestedZKTecoServiceApiKey()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ZKTecoService:ApiKey"] = "nested-secret" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var headers = new Metadata { { "x-api-key", "nested-secret" } };
        var ctx = new TestServerCallContext(requestHeaders: headers);

        var result = await interceptor.UnaryServerHandler("req", ctx, (r, c) => Task.FromResult("ok"));

        result.Should().Be("ok");
    }

    [Fact]
    public async Task UnaryServerHandler_AllowsHealthCheckWithoutApiKey()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var ctx = new TestServerCallContext(method: "/grpc.health.v1.Health/Check");

        var result = await interceptor.UnaryServerHandler("req", ctx, (r, c) => Task.FromResult("healthy"));

        result.Should().Be("healthy");
    }

    [Fact]
    public async Task UnaryServerHandler_ThrowsUnauthenticated_WhenHeaderMissing()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var ctx = new TestServerCallContext();

        var act = () => interceptor.UnaryServerHandler("req", ctx, (r, c) => Task.FromResult("ok"));

        var ex = await act.Should().ThrowAsync<RpcException>();
        ex.Which.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("wrong")]
    [InlineData("secret-124")]
    public async Task UnaryServerHandler_ThrowsUnauthenticated_WhenHeaderInvalid(string providedKey)
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var headers = new Metadata { { "x-api-key", providedKey } };
        var ctx = new TestServerCallContext(requestHeaders: headers);

        var act = () => interceptor.UnaryServerHandler("req", ctx, (r, c) => Task.FromResult("ok"));

        var ex = await act.Should().ThrowAsync<RpcException>();
        ex.Which.StatusCode.Should().Be(StatusCode.Unauthenticated);
    }

    [Fact]
    public async Task ServerStreamingServerHandler_ValidatesAndCallsContinuation()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var headers = new Metadata { { "x-api-key", "secret-123" } };
        var ctx = new TestServerCallContext(requestHeaders: headers);
        var called = false;

        await interceptor.ServerStreamingServerHandler(
            "req",
            Mock.Of<IServerStreamWriter<string>>(),
            ctx,
            (r, w, c) => { called = true; return Task.CompletedTask; });

        called.Should().BeTrue();
    }

    [Fact]
    public async Task ClientStreamingServerHandler_ValidatesAndCallsContinuation()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var headers = new Metadata { { "x-api-key", "secret-123" } };
        var ctx = new TestServerCallContext(requestHeaders: headers);

        var res = await interceptor.ClientStreamingServerHandler(
            Mock.Of<IAsyncStreamReader<string>>(),
            ctx,
            (s, c) => Task.FromResult("done"));

        res.Should().Be("done");
    }

    [Fact]
    public async Task DuplexStreamingServerHandler_ValidatesAndCallsContinuation()
    {
        var config = BuildConfig(new Dictionary<string, string?> { ["ApiKey"] = "secret-123" });
        var interceptor = new ApiKeyAuthInterceptor(config, _logger.Object);
        var headers = new Metadata { { "x-api-key", "secret-123" } };
        var ctx = new TestServerCallContext(requestHeaders: headers);
        var called = false;

        await interceptor.DuplexStreamingServerHandler(
            Mock.Of<IAsyncStreamReader<string>>(),
            Mock.Of<IServerStreamWriter<string>>(),
            ctx,
            (r, w, c) => { called = true; return Task.CompletedTask; });

        called.Should().BeTrue();
    }
}
