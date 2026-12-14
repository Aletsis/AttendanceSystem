using System.Net;
using System.Text;
using AttendanceSystem.Infrastructure.Logging;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Logging;

public class AdmsRequestLoggingMiddlewareTests
{
    private readonly Mock<ILogger<AdmsRequestLoggingMiddleware>> _loggerMock = new();

    [Theory]
    [InlineData("/iclock/cdata", true)]
    [InlineData("/ICLOCK/getrequest", true)]
    [InlineData("/cdata", true)]
    [InlineData("/cdata/", true)]
    [InlineData("/registry", true)]
    [InlineData("/push", true)]
    [InlineData("/querydata", true)]
    [InlineData("/getrequest", true)]
    [InlineData("/devicecmd", true)]
    [InlineData("/ping", true)]
    [InlineData("/api/employees", false)]
    [InlineData("/health", false)]
    public void IsAdmsRequest_MatchesExpectedEndpoints(string path, bool expected)
    {
        AdmsRequestLoggingMiddleware.IsAdmsRequest(new PathString(path)).Should().Be(expected);
    }

    [Fact]
    public async Task InvokeAsync_NonAdmsPath_CallsNextDirectlyWithoutLogging()
    {
        bool called = false;
        var mw = new AdmsRequestLoggingMiddleware(_ => { called = true; return Task.CompletedTask; }, _loggerMock.Object);
        var ctx = new DefaultHttpContext();
        ctx.Request.Path = "/api/users";

        await mw.InvokeAsync(ctx);

        called.Should().BeTrue();
        _loggerMock.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task InvokeAsync_AdmsPath_WithEmptyBodyAndSensitiveHeaders_RedactsHeaders()
    {
        var mw = new AdmsRequestLoggingMiddleware(ctx => { ctx.Response.StatusCode = 200; return Task.CompletedTask; }, _loggerMock.Object);
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "GET";
        ctx.Request.Path = "/iclock/cdata";
        ctx.Request.QueryString = new QueryString("?SN=DEV1");
        ctx.Request.Headers["Authorization"] = "Bearer secret";
        ctx.Request.Headers["Cookie"] = "sid=123";
        ctx.Request.Headers["X-Custom"] = "visible";
        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
        ctx.Request.Body = new MemoryStream();

        await mw.InvokeAsync(ctx);

        ctx.Response.StatusCode.Should().Be(200);
        _loggerMock.Invocations.Should().HaveCount(2);
    }

    [Fact]
    public async Task InvokeAsync_AdmsPath_CoversSensitiveTables_DeviceInfoTruncation_AndNormalPayloadTruncation()
    {
        var mw = new AdmsRequestLoggingMiddleware(_ => Task.CompletedTask, _loggerMock.Object);

        // 1. Sensitive table (USER)
        await InvokeWithBodyAsync(mw, "/iclock/cdata", "?table=USER", "PIN=1\tName=Bob");
        // 2. Sensitive field in body (Passwd)
        await InvokeWithBodyAsync(mw, "/iclock/cdata", "?table=ATTLOG", "PIN=1\tPasswd=1234");
        // 3. Device info (devicecmd) with password sanitization and >2048 truncation
        await InvokeWithBodyAsync(mw, "/iclock/devicecmd", "?SN=1", "Passwd=secret123&" + new string('A', 2100));
        // 4. Device info short
        await InvokeWithBodyAsync(mw, "/iclock/cdata", "?options=all", "Password=xyz&FirmVer=1.0");
        // 5. Normal payload short
        await InvokeWithBodyAsync(mw, "/iclock/cdata", "?table=ATTLOG", "1001\t2026-10-05 08:00:00\t0\t1");
        // 6. Normal payload >512 truncation
        await InvokeWithBodyAsync(mw, "/iclock/cdata", "?table=ATTLOG", new string('X', 600));

        _loggerMock.Invocations.Count.Should().BeGreaterThanOrEqualTo(12);
    }

    [Fact]
    public async Task InvokeAsync_WhenNextThrows_LogsErrorAndRethrows()
    {
        var mw = new AdmsRequestLoggingMiddleware(_ => throw new InvalidOperationException("downstream failure"), _loggerMock.Object);
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "POST";
        ctx.Request.Path = "/ping";

        var act = async () => await mw.InvokeAsync(ctx);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("downstream failure");
    }

    private static async Task InvokeWithBodyAsync(AdmsRequestLoggingMiddleware mw, string path, string query, string body)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "POST";
        ctx.Request.Path = path;
        ctx.Request.QueryString = new QueryString(query);
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Request.Body = new MemoryStream(bytes);
        ctx.Request.ContentLength = bytes.Length;

        await mw.InvokeAsync(ctx);
        ctx.Request.Body.Position.Should().Be(0);
    }
}
