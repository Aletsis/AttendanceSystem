using AttendanceSystem.Domain.Aggregates.ShiftRosterAggregate;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class RotationPatternTests
{
    [Fact]
    public void Create_Replace_MarkGeneratedThrough_AndEndBefore_ShouldWork()
    {
        var empId = EmployeeId.From("EMP-10");
        var start = new DateTime(2026, 1, 1, 10, 0, 0);
        var genThrough = new DateTime(2026, 3, 31, 15, 0, 0);

        ((Action)(() => RotationPattern.Create(null!, start, null, "{}", genThrough)))
            .Should().Throw<ArgumentNullException>();
        ((Action)(() => RotationPattern.Create(empId, start, null, "  ", genThrough)))
            .Should().Throw<DomainException>();

        var pattern = RotationPattern.Create(empId, start, null, "{\"type\":\"weekly\"}", genThrough);
        pattern.Id.Value.Should().NotBe(Guid.Empty);
        pattern.EmployeeId.Should().Be(empId);
        pattern.StartDate.Should().Be(new DateTime(2026, 1, 1));
        pattern.EndDate.Should().BeNull();
        pattern.IsIndefinite.Should().BeTrue();
        pattern.Definition.Should().Be("{\"type\":\"weekly\"}");
        pattern.GeneratedThrough.Should().Be(new DateTime(2026, 3, 31));
        pattern.UpdatedAt.Should().BeNull();

        // MarkGeneratedThrough with earlier or equal date is a no-op
        pattern.MarkGeneratedThrough(new DateTime(2026, 3, 15));
        pattern.GeneratedThrough.Should().Be(new DateTime(2026, 3, 31));
        pattern.UpdatedAt.Should().BeNull();

        // MarkGeneratedThrough with later date updates
        pattern.MarkGeneratedThrough(new DateTime(2026, 6, 30));
        pattern.GeneratedThrough.Should().Be(new DateTime(2026, 6, 30));
        pattern.UpdatedAt.Should().NotBeNull();

        // Replace validation and update
        ((Action)(() => pattern.Replace(start, null, "", genThrough))).Should().Throw<DomainException>();
        pattern.Replace(new DateTime(2026, 2, 1), new DateTime(2026, 12, 31), "{\"type\":\"biweekly\"}", new DateTime(2026, 5, 31));
        pattern.StartDate.Should().Be(new DateTime(2026, 2, 1));
        pattern.EndDate.Should().Be(new DateTime(2026, 12, 31));
        pattern.IsIndefinite.Should().BeFalse();
        pattern.Definition.Should().Be("{\"type\":\"biweekly\"}");
        pattern.GeneratedThrough.Should().Be(new DateTime(2026, 5, 31));

        // EndBefore trims EndDate and GeneratedThrough
        pattern.EndBefore(new DateTime(2026, 5, 1));
        pattern.EndDate.Should().Be(new DateTime(2026, 4, 30));
        pattern.GeneratedThrough.Should().Be(new DateTime(2026, 4, 30));

        // EndBefore with later date is a no-op
        pattern.EndBefore(new DateTime(2026, 8, 1));
        pattern.EndDate.Should().Be(new DateTime(2026, 4, 30));
    }
}
