using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class ShiftAdditionalTests
{
    [Fact]
    public void SetPaidLunchMinutes_ShouldValidateRangeAndSet()
    {
        var shift = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);

        ((Action)(() => shift.SetPaidLunchMinutes(-1))).Should().Throw<DomainException>();
        ((Action)(() => shift.SetPaidLunchMinutes(241))).Should().Throw<DomainException>();

        shift.SetPaidLunchMinutes(45);
        shift.PaidLunchMinutes.Should().Be(45);

        shift.SetPaidLunchMinutes(null);
        shift.PaidLunchMinutes.Should().BeNull();
    }

    [Fact]
    public void Create_ValidationErrorsForPartidoAndStandardShifts_ShouldThrow()
    {
        // Standard zero workHours
        ((Action)(() => Shift.Create("Bad", new TimeSpan(8, 0, 0), 10, TimeSpan.Zero, ShiftType.Matutino)))
            .Should().Throw<DomainException>();

        // Partido missing secondBlockEndTime
        ((Action)(() => Shift.Create("P1", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: null)))
            .Should().Throw<DomainException>();

        // Partido zero first block
        ((Action)(() => Shift.Create("P2", new TimeSpan(8, 0, 0), 10, TimeSpan.Zero, ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0))))
            .Should().Throw<DomainException>();

        // Partido zero second block
        ((Action)(() => Shift.Create("P3", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(14, 0, 0))))
            .Should().Throw<DomainException>();

        // Partido negative second block tolerance
        ((Action)(() => Shift.Create("P4", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0),
            secondBlockToleranceMinutes: -5)))
            .Should().Throw<DomainException>();
    }

    [Fact]
    public void Update_FlexiblePartidoAndStandardBranchesAndValidations_ShouldWork()
    {
        var shift = Shift.Create("Base", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino);

        // Basic validations
        ((Action)(() => shift.Update("", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Matutino)))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("Base", new TimeSpan(8, 0, 0), -1, TimeSpan.FromHours(8), ShiftType.Matutino)))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("Base", new TimeSpan(8, 0, 0), 10, TimeSpan.Zero, ShiftType.Matutino)))
            .Should().Throw<DomainException>();

        // Flexible validations & weekly update
        ((Action)(() => shift.Update("Flex", new TimeSpan(9, 0, 0), 0, TimeSpan.FromHours(8), ShiftType.Flexible,
            flexWindowEndTime: new TimeSpan(8, 0, 0), hasEntryWindow: true)))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("Flex", new TimeSpan(8, 0, 0), 0, TimeSpan.FromHours(8), ShiftType.Flexible,
            weeklyWorkHours: TimeSpan.FromHours(40))))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("Flex", new TimeSpan(8, 0, 0), 0, TimeSpan.Zero, ShiftType.Flexible,
            weeklyWorkHours: null)))
            .Should().Throw<DomainException>();

        shift.Update("FlexWeekly", new TimeSpan(8, 0, 0), 0, TimeSpan.Zero, ShiftType.Flexible,
            flexWindowEndTime: new TimeSpan(10, 0, 0), weeklyWorkHours: TimeSpan.FromHours(40), hasEntryWindow: true);
        shift.WeeklyWorkHours.Should().Be(TimeSpan.FromHours(40));
        shift.WorkHours.Should().Be(TimeSpan.Zero);

        // Partido validations & valid update (crossing midnight in block 2)
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: null, secondBlockEndTime: new TimeSpan(18, 0, 0))))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: null)))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.Zero, ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0))))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(14, 0, 0))))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(11, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0))))
            .Should().Throw<DomainException>();
        ((Action)(() => shift.Update("P", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0),
            secondBlockToleranceMinutes: -1)))
            .Should().Throw<DomainException>();

        shift.Update("PartidoOK", new TimeSpan(10, 0, 0), 10, TimeSpan.FromHours(4), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(22, 0, 0), secondBlockEndTime: new TimeSpan(2, 0, 0));
        shift.WorkHours.Should().Be(TimeSpan.FromHours(8));
        shift.SecondBlockToleranceMinutes.Should().Be(10);

        // Update with days
        var days = new[] { new ShiftDay(DayOfWeek.Monday, new TimeSpan(8, 0, 0), TimeSpan.FromHours(8)) };
        shift.Update("MixtoOK", new TimeSpan(8, 0, 0), 10, TimeSpan.FromHours(8), ShiftType.Mixto, days: days);
        shift.Days.Should().HaveCount(1);
    }
}
