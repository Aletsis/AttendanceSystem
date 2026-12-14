using AttendanceSystem.Domain.Aggregates.PeriodClosureAggregate;
using AttendanceSystem.Domain.Aggregates.SystemAlertAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class PeriodClosureAndAlertsTests
{
    [Fact]
    public void AttendancePeriodClosure_CloseContainsAndReopen_ShouldWork()
    {
        var start = new DateTime(2026, 3, 1, 10, 0, 0);
        var end = new DateTime(2026, 3, 15, 22, 0, 0);
        var closedAt = new DateTime(2026, 3, 16, 12, 0, 0, DateTimeKind.Utc);

        var closure = AttendancePeriodClosure.Close(start, end, " ", automatic: true, closedAt: closedAt);

        closure.Id.Should().NotBe(Guid.Empty);
        closure.StartDate.Should().Be(new DateTime(2026, 3, 1));
        closure.EndDate.Should().Be(new DateTime(2026, 3, 15));
        closure.ClosedBy.Should().Be("Sistema");
        closure.Automatic.Should().BeTrue();
        closure.ClosedAt.Should().Be(closedAt);
        closure.IsActive.Should().BeTrue();

        closure.Contains(new DateTime(2026, 3, 1)).Should().BeTrue();
        closure.Contains(new DateTime(2026, 3, 10)).Should().BeTrue();
        closure.Contains(new DateTime(2026, 3, 15)).Should().BeTrue();
        closure.Contains(new DateTime(2026, 2, 28)).Should().BeFalse();
        closure.Contains(new DateTime(2026, 3, 16)).Should().BeFalse();

        ((Action)(() => closure.Reopen("rh", "  "))).Should().Throw<DomainException>();

        var reopenedAt = new DateTime(2026, 3, 17, 9, 0, 0, DateTimeKind.Utc);
        closure.Reopen("  ", "  Ajuste de nómina  ", reopenedAt);

        closure.IsActive.Should().BeFalse();
        closure.ReopenedBy.Should().Be("Sistema");
        closure.ReopenReason.Should().Be("Ajuste de nómina");
        closure.ReopenedAt.Should().Be(reopenedAt);

        ((Action)(() => closure.Reopen("rh", "otro"))).Should().Throw<DomainException>();
    }

    [Fact]
    public void AttendancePeriodClosure_CloseWithEndBeforeStart_ShouldThrow()
    {
        var act = () => AttendancePeriodClosure.Close(new DateTime(2026, 3, 15), new DateTime(2026, 3, 1), "admin", false);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void SystemAlert_CreateUpdateAndResolve_ShouldWork()
    {
        var alert = SystemAlert.Create(AlertType.ScheduleIntegrity, "EMP-1", "Roster termina pronto");

        alert.Id.Value.Should().NotBe(Guid.Empty);
        alert.Type.Should().Be(AlertType.ScheduleIntegrity);
        alert.ReferenceId.Should().Be("EMP-1");
        alert.Message.Should().Be("Roster termina pronto");
        alert.IsResolved.Should().BeFalse();

        alert.UpdateMessage("Roster termina mañana");
        alert.Message.Should().Be("Roster termina mañana");

        alert.Resolve();
        alert.IsResolved.Should().BeTrue();
    }

    [Fact]
    public void SystemAlertId_AndRotationPatternId_ShouldValidateAndParse()
    {
        var guid = Guid.NewGuid();

        var alertId = SystemAlertId.From(guid);
        alertId.Value.Should().Be(guid);
        SystemAlertId.From(guid.ToString()).Should().Be(alertId);
        alertId.ToString().Should().Be(guid.ToString());
        ((Action)(() => SystemAlertId.From(Guid.Empty))).Should().Throw<DomainException>();

        var patternId = RotationPatternId.CreateNew();
        patternId.Value.Should().NotBe(Guid.Empty);
        RotationPatternId.From(guid).Should().Be(RotationPatternId.From(guid.ToString()));
        RotationPatternId.From(guid).ToString().Should().Be(guid.ToString());
        ((Action)(() => RotationPatternId.From(Guid.Empty))).Should().Throw<DomainException>();
    }
}
