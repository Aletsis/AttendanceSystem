using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Attendance.EventHandlers;
using AttendanceSystem.Domain.Entities;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Events;
using AttendanceSystem.Domain.ValueObjects;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Persistence.Outbox;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Persistence;

public class OutboxStoreAndProcessorTests
{
    private static AttendanceDbContext CreateInMemoryContext()
    {
        var opts = new DbContextOptionsBuilder<AttendanceDbContext>()
            .UseInMemoryDatabase($"OutboxTests_{Guid.NewGuid()}")
            .Options;
        return new AttendanceDbContext(opts, new Mock<IPublisher>().Object);
    }

    private static AttendanceRecordedEvent SampleEvent(string empId) =>
        new(AttendanceRecordId.From(Guid.NewGuid()), EmployeeId.From(empId), DateTime.UtcNow, CheckType.CheckIn);

    [Fact]
    public async Task OutboxStore_GetHealthAsync_AndReviveDeadLettersAsync_WorkWithInMemoryDb()
    {
        await using var ctx = CreateInMemoryContext();

        var ev1 = SampleEvent("1");
        var ev2 = SampleEvent("2");
        var ev3 = SampleEvent("3");

        var pendingMsg = OutboxMessage.Create(ev1, DomainEventJson.Serialize(ev1));
        var inFlightMsg = OutboxMessage.Create(ev2, DomainEventJson.Serialize(ev2));
        inFlightMsg.Lock("worker1", DateTime.UtcNow.AddMinutes(10));

        var deadMsg = OutboxMessage.Create(ev3, DomainEventJson.Serialize(ev3));
        for (int i = 0; i < 6; i++) deadMsg.MarkAsFailed("err");

        ctx.OutboxMessages.AddRange(pendingMsg, inFlightMsg, deadMsg);
        await ctx.SaveChangesAsync();

        var store = new OutboxStore(ctx);
        var health = await store.GetHealthAsync();

        health.Pending.Should().Be(1);
        health.InFlight.Should().Be(1);
        health.DeadLettered.Should().Be(1);
        health.RecentDeadLetters.Should().ContainSingle(d => d.MessageId == deadMsg.Id);

        var revived = await store.ReviveDeadLettersAsync(deadMsg.Id);
        revived.Should().Be(1);

        var healthAfter = await store.GetHealthAsync();
        healthAfter.DeadLettered.Should().Be(0);
    }

    [Fact]
    public async Task OutboxStore_PublishClaimedAsync_HandlesBatchSuccessFailureAndCancellation()
    {
        var publisher = new Mock<IPublisher>();
        var ev1 = SampleEvent("1");
        var ev2 = SampleEvent("2");
        var m1 = OutboxMessage.Create(ev1, DomainEventJson.Serialize(ev1));
        var m2 = OutboxMessage.Create(ev2, DomainEventJson.Serialize(ev2));

        // Batch publish succeeds + individual events succeed
        await OutboxStore.PublishClaimedAsync(new (OutboxMessage, INotification?)[] { (m1, ev1), (m2, ev2) }, publisher.Object, CancellationToken.None);
        m1.ProcessedOnUtc.Should().NotBeNull();
        m2.ProcessedOnUtc.Should().NotBeNull();
        publisher.Verify(p => p.Publish(It.IsAny<AttendanceRecordedBatch>(), It.IsAny<CancellationToken>()), Times.Once);

        // Deserialized publish (domainEvent == null) succeeds
        var m3 = OutboxMessage.Create(ev1, DomainEventJson.Serialize(ev1));
        await OutboxStore.PublishClaimedAsync(new (OutboxMessage, INotification?)[] { (m3, null) }, publisher.Object, CancellationToken.None);
        m3.ProcessedOnUtc.Should().NotBeNull();

        // Cancellation releases message without incrementing RetryCount
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelPub = new Mock<IPublisher>();
        cancelPub.Setup(p => p.Publish(It.IsAny<INotification>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cts.Token));
        var cancelMsg = OutboxMessage.Create(ev1, DomainEventJson.Serialize(ev1));
        await OutboxStore.PublishClaimedAsync(new (OutboxMessage, INotification?)[] { (cancelMsg, ev1) }, cancelPub.Object, cts.Token);
        cancelMsg.RetryCount.Should().Be(0);

        // Publish failure marks message failed
        var failPub = new Mock<IPublisher>();
        failPub.Setup(p => p.Publish(It.IsAny<INotification>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("handler error"));
        var failMsg = OutboxMessage.Create(ev1, DomainEventJson.Serialize(ev1));
        await OutboxStore.PublishClaimedAsync(new (OutboxMessage, INotification?)[] { (failMsg, ev1) }, failPub.Object, CancellationToken.None);
        failMsg.RetryCount.Should().Be(1);
        failMsg.Error.Should().Contain("handler error");
    }

    [Fact]
    public async Task OutboxBackgroundProcessor_ReturnsZeroWhenRestoreBlocksWrites_AndStartsStopsCleanly()
    {
        var restoreState = new Mock<IRestoreStateService>();
        restoreState.SetupGet(r => r.CanWrite).Returns(false);

        var services = new ServiceCollection();
        services.AddSingleton(restoreState.Object);
        using var sp = services.BuildServiceProvider();

        var processor = new OutboxBackgroundProcessor(sp, NullLogger<OutboxBackgroundProcessor>.Instance);
        (await processor.ProcessPendingMessagesAsync()).Should().Be(0);

        await processor.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await processor.StopAsync(CancellationToken.None);
    }
}
