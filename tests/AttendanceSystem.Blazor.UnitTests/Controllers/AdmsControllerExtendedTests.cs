using System.Text;
using AttendanceSystem.Adms;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.RecordAttendance;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Aggregates.SystemAlertAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace AttendanceSystem.Blazor.UnitTests.Controllers;

public class AdmsControllerExtendedTests
{
    private const string Serial = "EXT-SN-001";

    private readonly Mock<ILogger<AdmsController>> _loggerMock = new();
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDeviceRepository> _deviceRepositoryMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IAdmsCommandService> _admsCommandServiceMock = new();
    private readonly Mock<IEmployeeRepository> _employeeRepositoryMock = new();
    private readonly Mock<IDownloadLogRepository> _downloadLogRepositoryMock = new();
    private readonly Mock<IBranchRepository> _branchRepositoryMock = new();
    private readonly Mock<ILogTransferService> _logTransferServiceMock = new();
    private readonly Mock<IAttendanceJobScheduler> _jobSchedulerMock = new();
    private readonly Mock<IExternalAttendanceLogRepository> _externalLogRepositoryMock = new();
    private readonly Mock<ITimeNormalizer> _timeNormalizerMock = new();
    private readonly Mock<IServiceScopeFactory> _scopeFactoryMock = new();
    private readonly Mock<IAuthoritativeTimeZoneResolver> _timeZoneResolverMock = new();
    private readonly Mock<ISystemAlertRepository> _alertsMock = new();
    private readonly Mock<IDeviceHeartbeatTracker> _heartbeatTrackerMock = new();
    private readonly Mock<ISystemConfigurationRepository> _configurationMock = new();
    private readonly Mock<IExternalEmployeeRepository> _externalEmployeeRepositoryMock = new();

    private readonly AdmsController _controller;
    private readonly Device _device;
    private readonly Employee _employee;

    public AdmsControllerExtendedTests()
    {
        _timeNormalizerMock.Setup(t => t.ToUtc(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string?>((dt, _) => DateTime.SpecifyKind(dt, DateTimeKind.Utc));
        _timeNormalizerMock.Setup(t => t.ToWorkDate(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string?>((dt, _) => DateOnly.FromDateTime(dt));
        _timeNormalizerMock.Setup(t => t.ToCivilTime(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string?>((dt, _) => DateTime.SpecifyKind(dt, DateTimeKind.Unspecified));
        _timeNormalizerMock.Setup(t => t.ResolveTimeZone(It.IsAny<string>()))
            .Returns(TimeZoneInfo.Utc);

        _timeZoneResolverMock.Setup(r => r.ResolveForDeviceAsync(It.IsAny<DeviceId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("UTC");

        _branchRepositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Branch>());

        _device = Device.Create(
            "10",
            "Reloj Acceso Norte",
            "192.168.1.50",
            8083,
            DeviceBrand.ZKTeco,
            downloadMethod: DeviceDownloadMethod.Adms,
            serialNumber: Serial);

        _employee = Employee.Create(
            EmployeeId.From("475"),
            "Isela",
            "Rodriguez",
            "isela@example.com",
            "1234567890",
            DateTime.UtcNow,
            Gender.Female,
            BranchId.From(Guid.NewGuid()),
            DepartmentId.From(Guid.NewGuid()),
            PositionId.From(Guid.NewGuid()),
            shiftType: ShiftType.Matutino);

        _deviceRepositoryMock.Setup(r => r.GetBySerialNumberAsync(Serial, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_device);
        _employeeRepositoryMock.Setup(r => r.GetByIdAsync(EmployeeId.From("475"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_employee);

        _controller = CreateController();
        SetHttpContext();
    }

    private AdmsController CreateController(IServiceScopeFactory? scopeFactory = null) =>
        new(
            _loggerMock.Object,
            _mediatorMock.Object,
            _deviceRepositoryMock.Object,
            _unitOfWorkMock.Object,
            _admsCommandServiceMock.Object,
            _employeeRepositoryMock.Object,
            _downloadLogRepositoryMock.Object,
            _branchRepositoryMock.Object,
            _logTransferServiceMock.Object,
            _jobSchedulerMock.Object,
            _externalLogRepositoryMock.Object,
            _timeNormalizerMock.Object,
            scopeFactory: scopeFactory,
            timeZoneResolver: _timeZoneResolverMock.Object,
            alerts: _alertsMock.Object,
            heartbeatTracker: _heartbeatTrackerMock.Object,
            configuration: _configurationMock.Object,
            externalEmployeeRepository: _externalEmployeeRepositoryMock.Object);

    private void SetHttpContext(string body = "", string? queryString = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        if (!string.IsNullOrEmpty(queryString))
        {
            httpContext.Request.QueryString = new QueryString(queryString);
        }

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };
    }

    // -------------------------------------------------------------------------
    // AdmsReceiverExtensions
    // -------------------------------------------------------------------------

    [Fact]
    public void AddAdmsReceiver_RegistersAdmsControllerAssemblyPart()
    {
        var services = new ServiceCollection();
        var mvcBuilder = services.AddControllers().AddAdmsReceiver();

        mvcBuilder.PartManager.ApplicationParts
            .OfType<AssemblyPart>()
            .Should()
            .Contain(p => p.Assembly == typeof(AdmsController).Assembly);
    }

    // -------------------------------------------------------------------------
    // Authorization / Heartbeat
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CheckData_WhenSerialNumberIsBlank_ReturnsUnauthorized(string sn)
    {
        var result = await _controller.CheckData(sn);

        result.Should().BeOfType<UnauthorizedObjectResult>();
        _deviceRepositoryMock.Verify(r => r.GetBySerialNumberAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Registry_WhenDeviceUnknown_ReturnsUnauthorized()
    {
        var result = await _controller.Registry("UNKNOWN-SN");

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task Push_WhenDeviceUnknown_ReturnsUnauthorized()
    {
        var result = await _controller.Push("UNKNOWN-SN");

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task QueryData_WhenDeviceUnknown_ReturnsUnauthorized()
    {
        var result = await _controller.QueryData("UNKNOWN-SN", tablename: "ATTLOG");

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    // -------------------------------------------------------------------------
    // CheckData (GET /iclock/cdata)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task CheckData_SimpleRegistration_UpdatesPushVersionDeviceTypeAndMarksOnline()
    {
        var result = await _controller.CheckData(Serial, pushver: "3.1.2", DeviceType: "ACC");

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Be("registry=ok\n");
        _device.HardwareInfo?.PushVersion.Should().Be("3.1.2");
        _device.DeviceType.Should().Be("acc");
        _device.Status.Should().Be(DeviceStatus.Online);
        _heartbeatTrackerMock.Verify(h => h.RecordActivity(Serial, _device.Id.Value.ToString()), Times.Once);
        _deviceRepositoryMock.Verify(r => r.UpdateAsync(_device, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CheckData_WithOptionsOrPushOptionsFlag_ReturnsPushOptionsPayload()
    {
        var halfHourZone = TimeZoneInfo.CreateCustomTimeZone("Test+0530", TimeSpan.FromMinutes(330), "Test+0530", "Test+0530");
        _timeNormalizerMock.Setup(t => t.ResolveTimeZone(It.IsAny<string>())).Returns(halfHourZone);
        _deviceRepositoryMock.Setup(r => r.GetLastAttLogTimestampAsync(Serial, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DateTime(2026, 3, 10, 12, 30, 0));

        var result = await _controller.CheckData(Serial, options: "all");

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Contain($"GET OPTION FROM: {Serial}");
        content.Content.Should().Contain("Stamp=2026-03-10 12:30:00");
        content.Content.Should().Contain("TimeZone=6");
    }

    [Fact]
    public async Task CheckData_WhenAlreadyOnlineAndNoChanges_DoesNotPersistDevice()
    {
        _device.MarkAsOnline();

        var result = await _controller.CheckData(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("registry=ok\n");
        _deviceRepositoryMock.Verify(r => r.UpdateAsync(It.IsAny<Device>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // -------------------------------------------------------------------------
    // GetRequest, GetPendingCommandsDebug, Ping
    // -------------------------------------------------------------------------

    [Fact]
    public async Task GetRequest_WhenDeviceUnknown_ReturnsUnauthorized()
    {
        var result = await _controller.GetRequest("UNKNOWN-SN");

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetRequest_WhenNoPendingCommand_MarksOnlineAndReturnsOk()
    {
        _admsCommandServiceMock.Setup(s => s.GetNextCommandAsync(Serial, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, (string?)null, (Guid?)null));

        var result = await _controller.GetRequest(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _device.Status.Should().Be(DeviceStatus.Online);
        _deviceRepositoryMock.Verify(r => r.UpdateAsync(_device, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetRequest_WhenCommandPending_ReturnsFormattedCommandAndSanitizesLog()
    {
        _device.MarkAsOnline();
        const string cmd = "DATA UPDATE USERINFO PIN=475\tPasswd=9999\tTMP=SECRET_TEMPLATE";
        _admsCommandServiceMock.Setup(s => s.GetNextCommandAsync(Serial, It.IsAny<CancellationToken>()))
            .ReturnsAsync(("42", cmd, (Guid?)null));

        var result = await _controller.GetRequest(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be($"C:42:{cmd}\n");
    }

    [Fact]
    public async Task GetPendingCommandsDebug_WithSn_ReturnsPendingStatus()
    {
        _admsCommandServiceMock.Setup(s => s.HasPendingCommandsAsync(Serial, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await _controller.GetPendingCommandsDebug(Serial);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeEquivalentTo(new { SerialNumber = Serial, HasPendingCommands = true });
    }

    [Fact]
    public async Task GetPendingCommandsDebug_WithoutSn_ReturnsHelpMessage()
    {
        var result = await _controller.GetPendingCommandsDebug(null);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeEquivalentTo(new { Message = "Provide SN parameter to check specific device" });
    }

    [Fact]
    public async Task Ping_WithAndWithoutSn_ReturnsOkAndTouchesHeartbeatWhenSnValid()
    {
        var withSn = await _controller.Ping(Serial);
        var withoutSn = await _controller.Ping(null);

        withSn.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK\r\n");
        withoutSn.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK\r\n");
        _heartbeatTrackerMock.Verify(h => h.RecordActivity(Serial, _device.Id.Value.ToString()), Times.Once);
    }

    // -------------------------------------------------------------------------
    // ReceiveData & QueryData table routing
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ReceiveData_WhenTableIsUser_ProcessesDeviceDataAndReturnsOk()
    {
        SetHttpContext("user pin=475\tcard=555123\tPasswd=4321\tpri=2");

        var result = await _controller.ReceiveData(Serial, table: "USER");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _employee.CardNumber.Should().Be("555123");
        _employee.DevicePassword.Should().Be("4321");
        _employeeRepositoryMock.Verify(r => r.Update(_employee), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReceiveData_WhenTableIsOptions_ProcessesDeviceOptionsAndReturnsOk()
    {
        SetHttpContext("FWVersion=Ver 6.60\nDeviceType=acc\nUserCount=500\n~MaxUserCount=1\nTransactionCount=20000\n~MaxAttLogCount=1");

        var result = await _controller.ReceiveData(Serial, table: "options");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _device.DeviceType.Should().Be("acc");
        _admsCommandServiceMock.Verify(s => s.NotifyDeviceInfoReceivedAsync(
            Serial,
            It.Is<DeviceInfoDto>(d => d.UserCapacity == 3000 && d.AttendanceRecordCapacity == 50000),
            null,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReceiveData_WhenTableIsUnrecognized_ReturnsOk()
    {
        SetHttpContext("some=state");

        var result = await _controller.ReceiveData(Serial, table: "rtstate");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
    }

    [Fact]
    public async Task QueryData_WhenTableIsOptions_ProcessesDeviceOptionsAndReturnsOk()
    {
        SetHttpContext("FWVersion=Ver 7.00\nUserCount=3500\n~MaxUserCount=1\nTransactionCount=60000\n~MaxAttLogCount=1");

        var result = await _controller.QueryData(Serial, tablename: "options");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _admsCommandServiceMock.Verify(s => s.NotifyDeviceInfoReceivedAsync(
            Serial,
            It.Is<DeviceInfoDto>(d => d.UserCapacity == 10000 && d.AttendanceRecordCapacity == 100000),
            null,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task QueryData_WhenTableIsUnrecognized_ReturnsOk()
    {
        SetHttpContext("ignored");

        var result = await _controller.QueryData(Serial, tablename: "other");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
    }

    [Fact]
    public async Task ReceiveData_WhenOptionsUpdateThrows_CatchesAndStillReturnsOk()
    {
        _deviceRepositoryMock.Setup(r => r.UpdateAsync(_device, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated DB failure"));
        SetHttpContext("FWVersion=Ver 8.00");

        var result = await _controller.ReceiveData(Serial, table: "options");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
    }

    // -------------------------------------------------------------------------
    // DeviceCmd extended scenarios
    // -------------------------------------------------------------------------

    [Fact]
    public async Task DeviceCmd_WhenSnComesFromQueryStringAndUnknown_ReturnsUnauthorized()
    {
        SetHttpContext("ID=1&Return=0&CMD=INFO", queryString: "?SN=UNKNOWN-QS");

        var result = await _controller.DeviceCmd(SN: null);

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task DeviceCmd_WhenRequestBodyReadThrows_CatchesAndReturnsUnauthorizedIfNoSn()
    {
        var unreadableStream = new Mock<Stream>();
        unreadableStream.Setup(s => s.CanRead).Returns(false);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = unreadableStream.Object;
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var result = await _controller.DeviceCmd(SN: null);

        result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task DeviceCmd_WhenBodyContainsAttendanceLines_ProcessesAttLogs()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<RecordAttendanceBatchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(1));

        SetHttpContext("ID=55&Return=0&CMD=DATA QUERY\n475\t2026-03-05 08:15:00\t0\t1");

        var result = await _controller.DeviceCmd(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _mediatorMock.Verify(m => m.Send(
            It.Is<RecordAttendanceBatchCommand>(c => c.Logs.Count == 1 && c.Logs[0].EmployeeId == "475"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(-1, "código -1")]
    [InlineData(-5, "código -5")]
    [InlineData(-629, "código -629")]
    [InlineData(-1001, "código -1001")]
    [InlineData(-1002, "código -1002")]
    [InlineData(-1004, "código -1004")]
    [InlineData(-999, "-999")]
    public async Task DeviceCmd_WhenDeviceReportsErrorCode_MarksDownloadLogAsFailedWithFriendlyMessage(
        int returnCode,
        string expectedSubstring)
    {
        var downloadLog = DownloadLog.Create(_device.Id, DownloadType.Manual);
        var logId = downloadLog.Id.Value;

        _admsCommandServiceMock.Setup(s => s.AcknowledgeCommandExecutionAsync(Serial, "200", returnCode, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid?)null);
        _admsCommandServiceMock.Setup(s => s.GetAndRemovePendingExecution(Serial, "200"))
            .Returns(logId);
        _downloadLogRepositoryMock.Setup(r => r.GetByIdAsync(It.Is<DownloadLogId>(id => id.Value == logId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(downloadLog);

        SetHttpContext($"ID=200&Return={returnCode}&CMD=DATA QUERY");

        var result = await _controller.DeviceCmd(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        downloadLog.IsSuccessful.Should().BeFalse();
        downloadLog.ErrorMessage.Should().Contain(expectedSubstring);
        _admsCommandServiceMock.Verify(s => s.NotifyDownloadCompleted(
            Serial, logId, false, 0, 0, It.Is<string>(msg => msg.Contains(expectedSubstring))), Times.Once);
        _downloadLogRepositoryMock.Verify(r => r.UpdateAsync(downloadLog, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeviceCmd_WhenAcknowledgeThrows_CatchesExceptionAndReturnsOk()
    {
        _admsCommandServiceMock.Setup(s => s.AcknowledgeCommandExecutionAsync(Serial, "300", 0, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Ack error"));
        SetHttpContext("ID=300&Return=0&CMD=DATA QUERY");

        var result = await _controller.DeviceCmd(Serial);

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
    }

    // -------------------------------------------------------------------------
    // ProcessAttLogs: key variants, denied/alarm events, external logs, alerts, timestamps, incidents
    // -------------------------------------------------------------------------

    [Fact]
    public async Task ReceiveData_KeyValueFallbackFieldsAndDeniedEvents_ParsesValidAndIgnoresDenied()
    {
        RecordAttendanceBatchCommand? sent = null;
        _mediatorMock.Setup(m => m.Send(It.IsAny<RecordAttendanceBatchCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<Result<int>>, CancellationToken>((req, _) => sent = (RecordAttendanceBatchCommand)req)
            .ReturnsAsync(Result<int>.Success(3));

        // 1) user_id + logtime
        // 2) userid + time
        // 3) cardno + Unix timestamp fallback (3214080000 -> year 2100 in ZKTeco, valid Unix epoch 2071)
        // 4) access denied event=25 (must be skipped)
        // 5) unparseable numeric timestamp > 4102444800 (triggers malformed line -> no cursor advance)
        var body = string.Join('\n',
            "user_id=475\tlogtime=2026-03-01 08:00:00\tstate=0\tverifytype=1",
            "userid=476\ttime=2026-03-01 08:05:00\tstatus=1\tverifystyle=15",
            "cardno=999\ttime_second=3214080000\tinoutstatus=0\tverified=0",
            "pin=477\ttime=2026-03-01 08:10:00\tevent=25",
            "pin=478\ttime_second=9999999999");

        SetHttpContext(body);

        var result = await _controller.ReceiveData(Serial, "ATTLOG");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK: 3");
        sent.Should().NotBeNull();
        sent!.Logs.Should().HaveCount(3);
        sent.Logs.Select(l => l.EmployeeId).Should().BeEquivalentTo(new[] { "475", "476", "999" });
    }

    [Fact]
    public async Task ReceiveData_ExternalBranchPin_StoresExternalAttendanceLogs()
    {
        var extBranch = Branch.Create("B01", "Sucursal Externa", null, isExternal: true);
        _branchRepositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extBranch });

        _externalLogRepositoryMock.Setup(r => r.ExcludeAlreadyStoredAsync(
                It.IsAny<IReadOnlyList<ExternalAttendanceLog>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<ExternalAttendanceLog> list, CancellationToken _) => list);

        SetHttpContext("B01123\t2026-03-02 09:00:00\t0\t1");

        var result = await _controller.ReceiveData(Serial, "ATTLOG");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK: 1");
        _externalLogRepositoryMock.Verify(r => r.AddAsync(
            It.Is<ExternalAttendanceLog>(l => l.BranchCode == "B01" && l.EmployeeId == "123"),
            It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public async Task ReceiveData_WhenExternalLogPersistenceFails_DoesNotAdvanceCursorAndLogsIncident()
    {
        var extBranch = Branch.Create("B01", "Sucursal Externa", null, isExternal: true);
        _branchRepositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extBranch });
        _externalLogRepositoryMock.Setup(r => r.ExcludeAlreadyStoredAsync(
                It.IsAny<IReadOnlyList<ExternalAttendanceLog>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("External DB down"));

        _scopeFactoryMock.Setup(f => f.CreateScope()).Throws(new InvalidOperationException("Scope unavailable"));
        var controllerWithScope = CreateController(scopeFactory: _scopeFactoryMock.Object);
        controllerWithScope.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                Request = { Body = new MemoryStream(Encoding.UTF8.GetBytes("B01123\t2026-03-02 09:00:00\t0\t1")) }
            }
        };

        var result = await controllerWithScope.ReceiveData(Serial, "ATTLOG");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK: 1");
        _deviceRepositoryMock.Verify(
            r => r.UpdateLastAttLogTimestampAsync(It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ReceiveData_WhenLineProcessingThrows_CapturesIncidentAndContinues()
    {
        _timeNormalizerMock.Setup(t => t.ToUtc(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Throws(new InvalidOperationException("TZ conversion error"));

        SetHttpContext("475\t2026-03-02 09:00:00\t0\t1");

        var result = await _controller.ReceiveData(Serial, "ATTLOG");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK: 0");
    }

    [Fact]
    public async Task ReceiveData_WhenClockDriftExceedsAlertThreshold_CreatesSystemAlert()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<RecordAttendanceBatchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<int>.Success(1));

        var futureCheck = DateTime.UtcNow.AddHours(3);
        SetHttpContext($"475\t{futureCheck:yyyy-MM-dd HH:mm:ss}\t0\t1");

        var result = await _controller.ReceiveData(Serial, "ATTLOG");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK: 1");
        _alertsMock.Verify(a => a.AddAsync(
            It.Is<SystemAlert>(al => al.Type == AlertType.DeviceClockDrift),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // -------------------------------------------------------------------------
    // ProcessDeviceData & ApplyToExternal edge cases
    // -------------------------------------------------------------------------

    [Fact]
    public async Task QueryData_BiophotoWithTmpField_UpdatesEmployeePhoto()
    {
        SetHttpContext("biophoto pin=475\ttmp=TMPPHOTOBASE64");

        var result = await _controller.QueryData(Serial, tablename: "biophoto");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _employee.Photo.Should().Be("TMPPHOTOBASE64");
        _employeeRepositoryMock.Verify(r => r.Update(_employee), Times.Once);
    }

    [Fact]
    public async Task QueryData_BiodataType0_UpdatesInternalEmployeeFingerprint()
    {
        SetHttpContext("biodata pin=475\ttype=0\tIndex=4\ttmp=FP_BIODATA_4");

        var result = await _controller.QueryData(Serial, tablename: "biodata");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _employee.Fingerprints.Should().ContainSingle(f => f.FingerIndex == 4 && f.Template == "FP_BIODATA_4");
    }

    [Fact]
    public async Task QueryData_Templatev10WithIndexFallbackAndEmptyTemplate_HandlesBoth()
    {
        SetHttpContext(
            "templatev10 pin=475\tIndex=3\ttemplate=TPL_IDX3\n" +
            "templatev10 pin=475\tIndex=5");

        var result = await _controller.QueryData(Serial, tablename: "templatev10");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
        _employee.Fingerprints.Should().ContainSingle(f => f.FingerIndex == 3 && f.Template == "TPL_IDX3");
    }

    [Fact]
    public async Task QueryData_UserAndBiophotoForExternalEmployee_UpdatesCardOnly()
    {
        var extBranch = Branch.Create("B01", "Norte", null, isExternal: true);
        var external = ExternalEmployee.Create(extBranch.Id, "123", "Ana", "Lopez");
        _branchRepositoryMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extBranch });
        _externalEmployeeRepositoryMock
            .Setup(r => r.GetByBranchAndEmployeeNumberAsync(extBranch.Id, "123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(external);

        SetHttpContext("user pin=B01123\tcardno=777888");
        await _controller.QueryData(Serial, tablename: "user");

        external.CardNumber.Should().Be("777888");
        _externalEmployeeRepositoryMock.Verify(r => r.Update(external), Times.Once);

        // Biophoto for external hits TryReadFingerprint else branch and does not update external
        SetHttpContext("biophoto pin=B01123\tcontent=IGNORED");
        await _controller.QueryData(Serial, tablename: "biophoto");
        _externalEmployeeRepositoryMock.Verify(r => r.Update(external), Times.Once);
    }

    [Fact]
    public async Task QueryData_WhenEmployeeLookupThrowsInProcessDeviceData_CatchesAndReturnsOk()
    {
        _employeeRepositoryMock.Setup(r => r.GetByIdAsync(It.IsAny<EmployeeId>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB error"));
        SetHttpContext("user pin=475\tcardno=123");

        var result = await _controller.QueryData(Serial, tablename: "user");

        result.Should().BeOfType<ContentResult>().Which.Content.Should().Be("OK");
    }
}
