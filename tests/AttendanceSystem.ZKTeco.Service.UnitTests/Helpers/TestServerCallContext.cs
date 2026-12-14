using Grpc.Core;

namespace AttendanceSystem.ZKTeco.Service.UnitTests.Helpers;

internal sealed class TestServerCallContext : ServerCallContext
{
    private readonly string _method;
    private readonly string _host;
    private readonly DateTime _deadline;
    private readonly Metadata _requestHeaders;
    private readonly CancellationToken _cancellationToken;
    private readonly string _peer;
    private readonly Metadata _responseTrailers = new();
    private readonly AuthContext _authContext = new("test", new Dictionary<string, List<AuthProperty>>());
    private WriteOptions? _writeOptions;

    public TestServerCallContext(
        string method = "/zkteco.ZKTecoService/ConnectDevice",
        Metadata? requestHeaders = null,
        CancellationToken cancellationToken = default,
        string peer = "ipv4:127.0.0.1:5001")
    {
        _method = method;
        _host = "localhost";
        _deadline = DateTime.UtcNow.AddMinutes(5);
        _requestHeaders = requestHeaders ?? new Metadata();
        _cancellationToken = cancellationToken;
        _peer = peer;
    }

    protected override string MethodCore => _method;
    protected override string HostCore => _host;
    protected override string PeerCore => _peer;
    protected override DateTime DeadlineCore => _deadline;
    protected override Metadata RequestHeadersCore => _requestHeaders;
    protected override CancellationToken CancellationTokenCore => _cancellationToken;
    protected override Metadata ResponseTrailersCore => _responseTrailers;
    protected override Status StatusCore { get; set; }
    protected override WriteOptions? WriteOptionsCore { get => _writeOptions; set => _writeOptions = value; }
    protected override AuthContext AuthContextCore => _authContext;

    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
        => throw new NotSupportedException();

    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
}
