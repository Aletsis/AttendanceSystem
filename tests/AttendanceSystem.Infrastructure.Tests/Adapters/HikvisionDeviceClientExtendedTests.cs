using System.Net;
using System.Text;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Infrastructure.Adapters;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace AttendanceSystem.Infrastructure.Tests.Adapters;

public class HikvisionDeviceClientExtendedTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            => _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }

    private static HttpResponseMessage XmlOk(string xml) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(xml, Encoding.UTF8, "application/xml")
    };

    private static async Task<HikvisionDeviceClient> CreateConnectedAsync(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    {
        var client = new HikvisionDeviceClient(NullLogger<HikvisionDeviceClient>.Instance, new HttpClient(new StubHttpMessageHandler((req, ct) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/ISAPI/System/deviceInfo", StringComparison.Ordinal))
            {
                return Task.FromResult(XmlOk("<DeviceInfo><deviceName>H1</deviceName><serialNumber>SN1</serialNumber><model>M1</model><firmwareVersion>1.0</firmwareVersion></DeviceInfo>"));
            }
            return handler(req, ct);
        })));

        (await client.ConnectAsync("10.0.0.5", 80, null, "secret")).Should().BeTrue();
        return client;
    }

    [Fact]
    public async Task ConnectAsync_AndGetDeviceInfoAsync_HandleFailuresAndMissingTags()
    {
        var failClient = new HikvisionDeviceClient(NullLogger<HikvisionDeviceClient>.Instance,
            new HttpClient(new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)))));
        (await failClient.ConnectAsync("10.0.0.5", 80)).Should().BeFalse();

        var throwClient = new HikvisionDeviceClient(NullLogger<HikvisionDeviceClient>.Instance,
            new HttpClient(new StubHttpMessageHandler((_, _) => throw new HttpRequestException("down"))));
        (await throwClient.ConnectAsync("10.0.0.5", 80)).Should().BeFalse();

        var minimalClient = new HikvisionDeviceClient(NullLogger<HikvisionDeviceClient>.Instance,
            new HttpClient(new StubHttpMessageHandler((_, _) => Task.FromResult(XmlOk("<DeviceInfo></DeviceInfo>")))));
        (await minimalClient.ConnectAsync("10.0.0.5", 80)).Should().BeTrue();
        var info = await minimalClient.GetDeviceInfoAsync();
        info.Should().NotBeNull();
        info!.SerialNumber.Should().Be("Unknown");
        info.DeviceName.Should().Be("Hikvision");

        await minimalClient.DisconnectAsync();
    }

    [Fact]
    public async Task GetAttendanceLogsAsync_HandlesFirstPageFailure_Cancellation_Exception_AndMalformedXml()
    {
        var failClient = await CreateConnectedAsync((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)));
        var failed = await failClient.GetAttendanceLogsAsync("D1", null, null);
        failed.Status.Should().Be(DeviceReadStatus.Failed);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = await failClient.GetAttendanceLogsAsync("D1", DateTime.Today, DateTime.Today, cts.Token);
        cancelled.Status.Should().Be(DeviceReadStatus.Cancelled);

        int calls = 0;
        var partialExClient = await CreateConnectedAsync((_, _) =>
        {
            calls++;
            if (calls == 1)
            {
                return Task.FromResult(XmlOk("""
                    <AcsEventSearchResult>
                      <responseStatusStrg>MORE</responseStatusStrg>
                      <numOfMatches>1</numOfMatches>
                      <totalMatches>5</totalMatches>
                      <MatchList>
                        <AcsEvent><employeeNoString>10</employeeNoString><time>2026-10-05T08:00:00</time></AcsEvent>
                        <AcsEvent><employeeNoString></employeeNoString><time>2026-10-05T08:00:00</time></AcsEvent>
                        <AcsEvent><employeeNoString>11</employeeNoString><time>bad-time</time></AcsEvent>
                      </MatchList>
                    </AcsEventSearchResult>
                    """));
            }
            throw new InvalidOperationException("network drop");
        });
        var partial = await partialExClient.GetAttendanceLogsAsync("D1", DateTime.Today.AddDays(-1), DateTime.Today);
        partial.Status.Should().Be(DeviceReadStatus.Partial);
        partial.Records.Should().HaveCount(1);

        var throwFirstClient = await CreateConnectedAsync((_, _) => throw new InvalidOperationException("boom"));
        (await throwFirstClient.GetAttendanceLogsAsync("D1", DateTime.Today)).Status.Should().Be(DeviceReadStatus.Failed);

        var malformedClient = await CreateConnectedAsync((_, _) => Task.FromResult(XmlOk("<<<not xml")));
        (await malformedClient.GetAttendanceLogsAsync("D1", DateTime.Today)).Status.Should().Be(DeviceReadStatus.SuccessEmpty);

        var otherStatusClient = await CreateConnectedAsync((_, _) => Task.FromResult(XmlOk("""
            <AcsEventSearchResult>
              <responseStatusStrg>DONE</responseStatusStrg>
              <numOfMatches>1</numOfMatches>
              <totalMatches>10</totalMatches>
              <MatchList>
                <AcsEvent><employeeNoString>20</employeeNoString><time>2026-10-05T09:00:00</time></AcsEvent>
              </MatchList>
            </AcsEventSearchResult>
            """)));
        var doneRes = await otherStatusClient.GetAttendanceLogsAsync("D1", DateTime.Today);
        doneRes.Status.Should().Be(DeviceReadStatus.SuccessWithData);
        doneRes.Records.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetAllUsersAsync_PaginatesFacesAndUsers_AndHandlesErrors()
    {
        int faceCalls = 0;
        int userCalls = 0;
        var client = await CreateConnectedAsync((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("Face/Search"))
            {
                faceCalls++;
                return Task.FromResult(faceCalls == 1
                    ? XmlOk("<FaceInfoSearch><responseStatusStrg>MORE</responseStatusStrg><numOfMatches>1</numOfMatches><totalMatches>2</totalMatches><FaceInfo><employeeNo>1</employeeNo><faceData>BASE64_1</faceData></FaceInfo></FaceInfoSearch>")
                    : XmlOk("<FaceInfoSearch><responseStatusStrg>OK</responseStatusStrg><numOfMatches>1</numOfMatches><totalMatches>2</totalMatches><FaceInfo><employeeNo>2</employeeNo><faceData>BASE64_2</faceData></FaceInfo></FaceInfoSearch>"));
            }

            userCalls++;
            return Task.FromResult(userCalls == 1
                ? XmlOk("<UserInfoSearch><responseStatusStrg>MORE</responseStatusStrg><numOfMatches>1</numOfMatches><totalMatches>2</totalMatches><UserInfo><employeeNo>1</employeeNo><name>Ana</name><userType>normal</userType></UserInfo></UserInfoSearch>")
                : XmlOk("<UserInfoSearch><responseStatusStrg>OK</responseStatusStrg><numOfMatches>1</numOfMatches><totalMatches>2</totalMatches><UserInfo><employeeNo>2</employeeNo><name>Luis</name><userType>admin</userType></UserInfo></UserInfoSearch>"));
        });

        var users = await client.GetAllUsersAsync();
        users.Should().HaveCount(2);
        users[0].Photo.Should().Be("BASE64_1");
        users[1].Photo.Should().Be("BASE64_2");

        // Face search throws, user search returns HTTP error -> returns empty list without throwing
        var errClient = await CreateConnectedAsync((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("Face/Search"))
                throw new HttpRequestException("face err");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        (await errClient.GetAllUsersAsync()).Should().BeEmpty();

        // Malformed XML in face and user responses
        var badXmlClient = await CreateConnectedAsync((_, _) => Task.FromResult(XmlOk("<<broken")));
        (await badXmlClient.GetAllUsersAsync()).Should().BeEmpty();

        // User search throws
        var userThrowClient = await CreateConnectedAsync((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("Face/Search"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            throw new InvalidOperationException("user boom");
        });
        (await userThrowClient.GetAllUsersAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task UserAndDeviceOperations_CoverSuccessFailureAndExceptions()
    {
        string? lastTimeXml = null;
        var client = await CreateConnectedAsync(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/ISAPI/System/time") && req.Method == HttpMethod.Get)
                return XmlOk("<Time><localTime>2026-10-05T14:30:15-06:00</localTime></Time>");
            if (path.EndsWith("/ISAPI/System/time") && req.Method == HttpMethod.Put)
            {
                lastTimeXml = await req.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
            if (path.EndsWith("/ISAPI/AccessControl/UserInfo/Delete"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            if (path.EndsWith("/ISAPI/System/factoryReset"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            if (path.EndsWith("/ISAPI/AccessControl/UserInfo/Record"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            if (path.EndsWith("/ISAPI/AccessControl/UserInfo/Face/Record"))
                throw new HttpRequestException("face upload failed");
            if (path.EndsWith("/ISAPI/AccessControl/UserInfo/Search"))
                return XmlOk("<UserInfoSearch><UserInfo><employeeNo>42</employeeNo><name>Bob</name><userType>normal</userType></UserInfo></UserInfoSearch>");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        (await client.DeleteUserAsync("42")).Should().BeTrue();
        (await client.DeleteUserFingerprintsAsync("42")).Should().BeTrue();
        (await client.ResetToFactorySettingsAsync()).Should().BeTrue();

        var deviceTime = await client.GetDeviceTimeAsync();
        deviceTime.Should().Be(new DateTime(2026, 10, 5, 14, 30, 15, DateTimeKind.Unspecified));

        (await client.SetDeviceTimeAsync(new DateTime(2026, 10, 5, 15, 0, 0))).Should().BeTrue();
        lastTimeXml.Should().NotContain("<timeZone>");

        (await client.SetDeviceClockAsync(new DateTime(2026, 10, 5, 15, 0, 0), TimeSpan.FromHours(-6))).Should().BeTrue();
        lastTimeXml.Should().Contain("CST+6:00:00");

        (await client.SetDeviceClockAsync(new DateTime(2026, 10, 5, 15, 0, 0), TimeSpan.FromHours(2))).Should().BeTrue();
        lastTimeXml.Should().Contain("CST-2:00:00");

        // SetUserAsync succeeds even if photo upload throws
        var user = new DeviceUserDto("42", "Bob", "", (int)DevicePrivilege.User, true, Photo: "PHOTO_DATA");
        (await client.SetUserAsync(user)).Should().BeTrue();

        var fetched = await client.GetUserAsync("42");
        fetched.Should().NotBeNull();
        fetched!.UserId.Should().Be("42");
        fetched.Name.Should().Be("Bob");

        // Error & exception paths
        var throwClient = await CreateConnectedAsync((_, _) => throw new HttpRequestException("err"));
        (await throwClient.DeleteUserAsync("42")).Should().BeFalse();
        (await throwClient.ResetToFactorySettingsAsync()).Should().BeFalse();
        (await throwClient.GetDeviceTimeAsync()).Should().BeNull();
        (await throwClient.SetDeviceTimeAsync(DateTime.Now)).Should().BeFalse();
        (await throwClient.SetUserAsync(user)).Should().BeFalse();
        (await throwClient.GetUserAsync("42")).Should().BeNull();

        var errHttpClient = await CreateConnectedAsync((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        (await errHttpClient.GetDeviceTimeAsync()).Should().BeNull();
        (await errHttpClient.GetUserAsync("42")).Should().BeNull();
    }
}
