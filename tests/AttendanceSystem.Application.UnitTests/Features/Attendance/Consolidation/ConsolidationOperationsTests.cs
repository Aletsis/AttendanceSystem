using System;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Repositories;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Attendance.Consolidation;

public class ConsolidationOperationsTests
{
    [Fact]
    public async Task GetConsolidationStatus_WithPendingTimestamps_ComputesAges()
    {
        var repo = new Mock<IAttendanceConsolidationRepository>();
        var outbox = new Mock<IOutboxMonitor>();

        var oldestReq = DateTime.UtcNow.AddMinutes(-15);
        var oldestEvt = DateTime.UtcNow.AddMinutes(-5);
        var reqHealth = new ConsolidationHealth(3, 1, 2, oldestReq, 2, Array.Empty<AttendanceConsolidationRequest>());
        var outboxHealth = new OutboxHealth(4, 0, 1, oldestEvt, Array.Empty<OutboxFailure>());

        repo.Setup(r => r.GetHealthAsync(25, It.IsAny<CancellationToken>())).ReturnsAsync(reqHealth);
        outbox.Setup(o => o.GetHealthAsync(25, It.IsAny<CancellationToken>())).ReturnsAsync(outboxHealth);

        var handler = new GetConsolidationStatusQueryHandler(repo.Object, outbox.Object);
        var result = await handler.Handle(new GetConsolidationStatusQuery(25), CancellationToken.None);

        result.Requests.Should().Be(reqHealth);
        result.Outbox.Should().Be(outboxHealth);
        result.OldestPendingRequestAge.Should().NotBeNull();
        result.OldestPendingRequestAge!.Value.TotalMinutes.Should().BeGreaterThanOrEqualTo(14);
        result.OldestPendingEventAge.Should().NotBeNull();
        result.OldestPendingEventAge!.Value.TotalMinutes.Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task GetConsolidationStatus_WithoutPendingTimestamps_ReturnsNullAges()
    {
        var repo = new Mock<IAttendanceConsolidationRepository>();
        var outbox = new Mock<IOutboxMonitor>();

        repo.Setup(r => r.GetHealthAsync(20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsolidationHealth(0, 0, 0, null, 0, Array.Empty<AttendanceConsolidationRequest>()));
        outbox.Setup(o => o.GetHealthAsync(20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OutboxHealth(0, 0, 0, null, Array.Empty<OutboxFailure>()));

        var handler = new GetConsolidationStatusQueryHandler(repo.Object, outbox.Object);
        var result = await handler.Handle(new GetConsolidationStatusQuery(), CancellationToken.None);

        result.OldestPendingRequestAge.Should().BeNull();
        result.OldestPendingEventAge.Should().BeNull();
    }

    [Fact]
    public async Task RetryFailedConsolidations_SignalsWakeupOnlyWhenCountPositive()
    {
        var repo = new Mock<IAttendanceConsolidationRepository>();
        var wakeup = new Mock<IConsolidationWakeup>();
        var handler = new RetryFailedConsolidationsCommandHandler(repo.Object, wakeup.Object);

        repo.Setup(r => r.RetryFailedAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(0);
        var r0 = await handler.Handle(new RetryFailedConsolidationsCommand(), CancellationToken.None);
        r0.IsSuccess.Should().BeTrue();
        r0.Value.Should().Be(0);
        wakeup.Verify(w => w.Signal(), Times.Never);

        var id = Guid.NewGuid();
        repo.Setup(r => r.RetryFailedAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(3);
        var r3 = await handler.Handle(new RetryFailedConsolidationsCommand(id), CancellationToken.None);
        r3.IsSuccess.Should().BeTrue();
        r3.Value.Should().Be(3);
        wakeup.Verify(w => w.Signal(), Times.Once);
    }

    [Fact]
    public async Task RetryDeadLetteredEvents_DelegatesToOutboxMonitor()
    {
        var outbox = new Mock<IOutboxMonitor>();
        var msgId = Guid.NewGuid();
        outbox.Setup(o => o.ReviveDeadLettersAsync(msgId, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var handler = new RetryDeadLetteredEventsCommandHandler(outbox.Object);
        var res = await handler.Handle(new RetryDeadLetteredEventsCommand(msgId), CancellationToken.None);

        res.IsSuccess.Should().BeTrue();
        res.Value.Should().Be(2);
    }
}
