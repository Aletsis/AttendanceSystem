using AttendanceSystem.Domain.Entities;
using AttendanceSystem.Domain.Primitives;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Entities;

public class OutboxMessageTests
{
    private sealed record SimpleDomainEvent(string Payload, DateTime OccurredOn) : DomainEvent(OccurredOn)
    {
        public SimpleDomainEvent(string payload) : this(payload, DateTime.UtcNow) { }
    }

    [Fact]
    public void Create_ShouldPopulateFieldsFromDomainEvent()
    {
        var ev = new SimpleDomainEvent("hello");
        var msg = OutboxMessage.Create(ev, "{\"payload\":\"hello\"}");

        msg.Id.Should().Be(ev.EventId);
        msg.Type.Should().Contain(nameof(SimpleDomainEvent));
        msg.Content.Should().Be("{\"payload\":\"hello\"}");
        msg.OccurredOnUtc.Kind.Should().Be(DateTimeKind.Utc);
        msg.ProcessedOnUtc.Should().BeNull();
        msg.RetryCount.Should().Be(0);
        msg.Error.Should().BeNull();
        msg.LockedBy.Should().BeNull();
        msg.LockedUntilUtc.Should().BeNull();
        msg.NextAttemptOnUtc.Should().BeNull();
        msg.DeadLetteredOnUtc.Should().BeNull();
    }

    [Fact]
    public void Lock_AndRelease_ShouldSetAndClearLease()
    {
        var msg = OutboxMessage.Create(new SimpleDomainEvent("x"), "{}");
        var until = DateTime.UtcNow.AddMinutes(5);

        msg.Lock("worker-1", until);
        msg.LockedBy.Should().Be("worker-1");
        msg.LockedUntilUtc.Should().Be(until);

        msg.Release();
        msg.LockedBy.Should().BeNull();
        msg.LockedUntilUtc.Should().BeNull();
    }

    [Fact]
    public void MarkAsProcessed_ShouldSetProcessedAndClearErrorAndLock()
    {
        var msg = OutboxMessage.Create(new SimpleDomainEvent("x"), "{}");
        msg.Lock("worker-1", DateTime.UtcNow.AddMinutes(5));
        msg.MarkAsFailed("transient error", maxAttempts: 5, baseBackoff: TimeSpan.FromSeconds(10));

        msg.Lock("worker-2", DateTime.UtcNow.AddMinutes(5));
        msg.MarkAsProcessed();

        msg.ProcessedOnUtc.Should().NotBeNull();
        msg.Error.Should().BeNull();
        msg.LockedBy.Should().BeNull();
        msg.LockedUntilUtc.Should().BeNull();
    }

    [Fact]
    public void MarkAsFailed_ShouldApplyExponentialBackoffCapAtOneHourAndDeadLetterOnMaxAttempts()
    {
        var msg = OutboxMessage.Create(new SimpleDomainEvent("x"), "{}");
        msg.Lock("worker-1", DateTime.UtcNow.AddMinutes(5));

        var before1 = DateTime.UtcNow;
        msg.MarkAsFailed("err 1", maxAttempts: 3, baseBackoff: TimeSpan.FromMinutes(40));
        msg.RetryCount.Should().Be(1);
        msg.Error.Should().Be("err 1");
        msg.DeadLetteredOnUtc.Should().BeNull();
        msg.NextAttemptOnUtc.Should().NotBeNull();
        (msg.NextAttemptOnUtc!.Value - before1).Should().BeCloseTo(TimeSpan.FromMinutes(40), TimeSpan.FromSeconds(5));

        // Second attempt doubles to 80 min, capped at 1 hour
        var before2 = DateTime.UtcNow;
        msg.MarkAsFailed("err 2", maxAttempts: 3, baseBackoff: TimeSpan.FromMinutes(40));
        msg.RetryCount.Should().Be(2);
        msg.DeadLetteredOnUtc.Should().BeNull();
        (msg.NextAttemptOnUtc!.Value - before2).Should().BeCloseTo(TimeSpan.FromHours(1), TimeSpan.FromSeconds(5));

        // Third attempt hits maxAttempts -> dead lettered
        msg.MarkAsFailed("err 3", maxAttempts: 3, baseBackoff: TimeSpan.FromMinutes(40));
        msg.RetryCount.Should().Be(3);
        msg.DeadLetteredOnUtc.Should().NotBeNull();
        msg.NextAttemptOnUtc.Should().BeNull();

        // Revive resets dead-letter state
        msg.Revive();
        msg.DeadLetteredOnUtc.Should().BeNull();
        msg.RetryCount.Should().Be(0);
        msg.NextAttemptOnUtc.Should().BeNull();
        msg.LockedBy.Should().BeNull();
        msg.LockedUntilUtc.Should().BeNull();
    }

    [Fact]
    public void ApplicationUser_ShouldHaveExpectedDefaultsAndSettableProperties()
    {
        var user = new ApplicationUser
        {
            FullName = "Jane Doe",
            IsActive = false,
            LastModifiedAt = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        user.FullName.Should().Be("Jane Doe");
        user.IsActive.Should().BeFalse();
        user.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        user.LastModifiedAt.Should().Be(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
    }
}
