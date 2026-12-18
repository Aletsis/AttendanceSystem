using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Xunit;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class TemporaryExitNotesTests
{
    private static readonly EmployeeId Emp = EmployeeId.From("100");
    private static readonly DateTime Day = new(2026, 10, 19);

    [Fact]
    public void ClassifyExit_MultipleExitsSameDay_PreservesDistinctNotesAndClearsOnUnclassify()
    {
        var exit1 = Guid.NewGuid();
        var exit2 = Guid.NewGuid();
        var adjustment = AttendanceAdjustment.Create(Emp, Day, "rh");

        adjustment.ClassifyExit(exit1, TemporaryExitStatus.ApprovedPaid, "rh", "Cita médica");
        adjustment.ClassifyExit(exit2, TemporaryExitStatus.ApprovedUnpaid, "rh", "Trámite personal");

        adjustment.ExitNotes[exit1].Should().Be("Cita médica");
        adjustment.ExitNotes[exit2].Should().Be("Trámite personal");

        // Retirar la primera salida limpia solo su nota y conserva la segunda
        adjustment.ClassifyExit(exit1, null, "rh");
        adjustment.ExitClassifications.Should().NotContainKey(exit1);
        adjustment.ExitNotes.Should().NotContainKey(exit1);
        adjustment.ExitNotes[exit2].Should().Be("Trámite personal");
        adjustment.TemporaryExitNote.Should().Be("Trámite personal");

        // Retirar la última salida limpia también TemporaryExitNote
        adjustment.ClassifyExit(exit2, null, "rh");
        adjustment.ExitNotes.Should().BeEmpty();
        adjustment.TemporaryExitNote.Should().BeNull();
    }

    [Fact]
    public void ReplacePunch_MigratesExitNotesAlongWithClassification()
    {
        var original = AttendanceRecordId.CreateNew();
        var replacement = AttendanceRecordId.CreateNew();
        var adjustment = AttendanceAdjustment.Create(Emp, Day, "rh");

        adjustment.ClassifyExit(original.Value, TemporaryExitStatus.ApprovedPaid, "rh", "Comisión externa");

        var changed = adjustment.ReplaceRecord(original, replacement, Day.AddHours(10), "rh");

        changed.Should().BeTrue();
        adjustment.ExitClassifications.Should().NotContainKey(original.Value);
        adjustment.ExitClassifications[replacement.Value].Should().Be(TemporaryExitStatus.ApprovedPaid);
        adjustment.ExitNotes.Should().NotContainKey(original.Value);
        adjustment.ExitNotes[replacement.Value].Should().Be("Comisión externa");
    }

    [Fact]
    public void DailyAttendance_ApplyAdjustment_MapsIndividualExitNotes()
    {
        var exit1 = Guid.NewGuid();
        var exit2 = Guid.NewGuid();
        var daily = DailyAttendance.Create(Emp, Day, shift: null, checkIn: Day.AddHours(8), checkOut: Day.AddHours(17));
        daily.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(exit1, Day.AddHours(10), Day.AddHours(10.5), 30, TemporaryExitStatus.Pending),
            new TemporaryExit(exit2, Day.AddHours(14), Day.AddHours(15), 60, TemporaryExitStatus.Pending)
        }, paidLunchMinutes: 0);

        var adjustment = AttendanceAdjustment.Create(Emp, Day, "rh");
        adjustment.ClassifyExit(exit1, TemporaryExitStatus.ApprovedPaid, "rh", "Cita médica");
        adjustment.ClassifyExit(exit2, TemporaryExitStatus.ApprovedUnpaid, "rh", "Banco");

        daily.ApplyAdjustment(adjustment);

        daily.TemporaryExits.Should().HaveCount(2);
        daily.TemporaryExits.Single(e => e.ExitRecordId == exit1).Note.Should().Be("Cita médica");
        daily.TemporaryExits.Single(e => e.ExitRecordId == exit2).Note.Should().Be("Banco");

        // Al quitar clasificación, se limpia la nota de la salida restaurada
        adjustment.ClassifyExit(exit1, null, "rh");
        daily.ApplyAdjustment(adjustment);
        daily.TemporaryExits.Single(e => e.ExitRecordId == exit1).Note.Should().BeNull();
        daily.TemporaryExits.Single(e => e.ExitRecordId == exit2).Note.Should().Be("Banco");
    }
}
