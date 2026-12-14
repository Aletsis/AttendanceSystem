using AttendanceSystem.Infrastructure.Adapters;
using AttendanceSystem.Infrastructure.Logging;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.ZKTeco.Grpc;
using FluentAssertions;
using Grpc.Core;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class MiscServicesAndAdaptersTests
{
    private sealed record DummyRequest(string Value) : IRequest<string>;

    private static AsyncUnaryCall<T> Reply<T>(T value) => new(
        Task.FromResult(value),
        Task.FromResult(new Metadata()),
        () => Status.DefaultSuccess,
        () => new Metadata(),
        () => { });

    private static AsyncUnaryCall<T> Fault<T>(Exception ex) => new(
        Task.FromException<T>(ex),
        Task.FromResult(new Metadata()),
        () => new Status(StatusCode.Internal, ex.Message),
        () => new Metadata(),
        () => { });

    [Fact]
    public async Task LoggingBehavior_LogsAndReturnsResponse_AndRethrowsOnException()
    {
        var sut = new LoggingBehavior<DummyRequest, string>(NullLogger<LoggingBehavior<DummyRequest, string>>.Instance);

        var res = await sut.Handle(new DummyRequest("ok"), _ => Task.FromResult("done"), CancellationToken.None);
        res.Should().Be("done");

        var act = () => sut.Handle(new DummyRequest("bad"), _ => throw new InvalidOperationException("boom"), CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
    }

    [Fact]
    public async Task GrpcZKTecoDiscoveryService_HandlesSuccessFailureAndException()
    {
        var grpc = new Mock<ZKTecoService.ZKTecoServiceClient>();
        var sut = new GrpcZKTecoDiscoveryService(grpc.Object, NullLogger<GrpcZKTecoDiscoveryService>.Instance);

        var okResp = new DiscoverDevicesResponse { Success = true };
        okResp.Devices.Add(new DiscoveredDevice { IpAddress = "10.0.0.5", SerialNumber = "SN1", DeviceName = "ZK", MacAddress = "AA", FirmwareVersion = "1.0", Port = 4370 });
        grpc.Setup(c => c.DiscoverDevicesAsync(It.IsAny<DiscoverDevicesRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(okResp));
        (await sut.DiscoverDevicesAsync()).Should().ContainSingle(d => d.SerialNumber == "SN1");

        grpc.Setup(c => c.DiscoverDevicesAsync(It.IsAny<DiscoverDevicesRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Reply(new DiscoverDevicesResponse { Success = false, Message = "none" }));
        (await sut.DiscoverDevicesAsync()).Should().BeEmpty();

        grpc.Setup(c => c.DiscoverDevicesAsync(It.IsAny<DiscoverDevicesRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(Fault<DiscoverDevicesResponse>(new InvalidOperationException("err")));
        (await sut.DiscoverDevicesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeviceLockService_SerializesAccessAndRejectsConcurrentTryExecute()
    {
        var sut = new DeviceLockService();
        int count = 0;

        await sut.ExecuteWithLockAsync("DEV1", () => { count++; return Task.CompletedTask; }, CancellationToken.None);
        count.Should().Be(1);

        var gate = new TaskCompletionSource();
        var entered = new TaskCompletionSource();

        var holdTask = sut.ExecuteWithLockAsync("DEV1", async () =>
        {
            entered.SetResult();
            await gate.Task;
        }, CancellationToken.None);

        await entered.Task;
        var acquiredWhileHeld = await sut.TryExecuteWithLockAsync("DEV1", () => Task.CompletedTask, CancellationToken.None);
        acquiredWhileHeld.Should().BeFalse();

        gate.SetResult();
        await holdTask;

        var acquiredAfter = await sut.TryExecuteWithLockAsync("DEV1", () => { count++; return Task.CompletedTask; }, CancellationToken.None);
        acquiredAfter.Should().BeTrue();
        count.Should().Be(2);
    }

    [Fact]
    public void CloudDataSourceProvider_CachesDataSourcesTracksSchemaAndDisposes()
    {
        var cs = "Host=127.0.0.1;Port=5432;Database=cloud;Username=u;Password=p";
        using var sut = new CloudDataSourceProvider();

        sut.IsSchemaEnsured(cs).Should().BeFalse();
        sut.MarkSchemaEnsured(cs);
        sut.IsSchemaEnsured(cs).Should().BeTrue();

        var ds1 = sut.GetDataSource(cs);
        var ds2 = sut.GetDataSource(cs);
        ds1.Should().BeSameAs(ds2);
    }

    [Fact]
    public void TimeNormalizer_CoversAllConversionAndFallbackPaths()
    {
        var sut = new TimeNormalizer(NullLogger<TimeNormalizer>.Instance);

        // Windows ID -> IANA mapping on macOS/Linux, plus unknown fallback
        sut.ResolveTimeZone("Central Standard Time (Mexico)").Should().NotBeNull();
        sut.ResolveTimeZone("Invalid/TimeZone_XYZ").Should().NotBeNull();
        sut.ResolveTimeZone(null).Should().NotBeNull();

        // Already UTC returned as-is
        var utc = new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
        sut.ToUtc(utc, "America/Mexico_City").Should().Be(utc);

        // DST spring-forward invalid time & fall-back ambiguous time in America/New_York
        var invalidTime = new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Unspecified);
        sut.ToUtc(invalidTime, "America/New_York").Kind.Should().Be(DateTimeKind.Utc);

        var ambiguousTime = new DateTime(2026, 11, 1, 1, 30, 0, DateTimeKind.Unspecified);
        sut.ToUtc(ambiguousTime, "America/New_York").Kind.Should().Be(DateTimeKind.Utc);

        // ToWorkDate, ToCivilTime (unspecified treated as UTC), GetCivilWindowInUtc
        var workDate = sut.ToWorkDate(utc, "America/Mexico_City");
        workDate.Should().Be(new DateOnly(2026, 10, 5));

        var civil = sut.ToCivilTime(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), "America/Mexico_City");
        civil.Hour.Should().Be(6);

        var (startUtc, endUtc) = sut.GetCivilWindowInUtc(new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 5), "America/Mexico_City");
        (endUtc - startUtc).Should().Be(TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task JobExclusionLock_InMemory_AcquiresBlocksConcurrentAndReleases()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"JobLock_{Guid.NewGuid()}")
            .Options;
        await using var ctx = new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
        var sut = new JobExclusionLock(ctx);
        var jobName = $"job-{Guid.NewGuid():N}";

        var hold1 = await sut.TryAcquireAsync(jobName, CancellationToken.None);
        hold1.Should().NotBeNull();

        var hold2 = await sut.TryAcquireAsync(jobName, CancellationToken.None);
        hold2.Should().BeNull();

        await hold1!.DisposeAsync();

        var hold3 = await sut.TryAcquireAsync(jobName, CancellationToken.None);
        hold3.Should().NotBeNull();
        await hold3!.DisposeAsync();
    }
}
