using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Xunit;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class MutationCoverageDomainTests
{
    private static readonly EmployeeId Emp = EmployeeId.From("700");
    private static readonly DateTime Day = new(2026, 10, 19);

    [Fact]
    public void DailyAttendance_CivilTimes_Issues_OpenInterval_AndNeedsReview()
    {
        var shift = Shift.Create("Partido", new TimeSpan(8, 0, 0), 10, new TimeSpan(4, 0, 0), ShiftType.Partido,
            secondBlockStartTime: new TimeSpan(14, 0, 0), secondBlockEndTime: new TimeSpan(18, 0, 0));
        var checkInUtc = new DateTime(2026, 10, 19, 14, 0, 0, DateTimeKind.Utc);
        var b1OutUtc = new DateTime(2026, 10, 19, 18, 0, 0, DateTimeKind.Utc);
        var b2InUtc = new DateTime(2026, 10, 19, 20, 0, 0, DateTimeKind.Utc);
        var checkOutUtc = new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc);

        var daily = DailyAttendance.Create(
            Emp, Day, shift, checkInUtc, checkOutUtc,
            timeZoneId: "America/Mexico_City",
            isAutoDetectedShift: true);
        daily.SetBlock1CheckOut(b1OutUtc, AttendanceRecordId.CreateNew());
        daily.SetBlock2CheckIn(b2InUtc, AttendanceRecordId.CreateNew());

        daily.CivilCheckIn.Should().NotBeNull();
        daily.CivilCheckOut.Should().NotBeNull();
        daily.CivilBlock1CheckOut.Should().NotBeNull();
        daily.CivilBlock2CheckIn.Should().NotBeNull();
        daily.Notes.Should().Contain(n => n.Contains("Turno detectado automáticamente"));

        // AddCalculationIssue: ignores blank, concatenates with " | ", truncates at 500
        daily.AddCalculationIssue("   ");
        daily.CalculationIssue.Should().BeNull();
        daily.AddCalculationIssue("Incidencia uno");
        daily.AddCalculationIssue("Incidencia dos");
        daily.CalculationIssue.Should().Be("Incidencia uno | Incidencia dos");
        daily.RequiresReview.Should().BeTrue();
        daily.Notes.Should().Contain("Incidencia: Incidencia uno");
        daily.Notes.Should().Contain("Incidencia: Incidencia dos");
        daily.AttendanceNote.Should().Contain("Incidencia uno");

        daily.AddCalculationIssue(new string('X', 600));
        daily.CalculationIssue!.Length.Should().Be(500);

        // MarkOpenInterval
        var openDaily = DailyAttendance.Create(Emp, Day, shift, checkInUtc, null, timeZoneId: null);
        openDaily.CivilCheckIn.Should().NotBeNull();
        openDaily.CivilCheckOut.Should().BeNull();
        openDaily.MarkOpenInterval("Tramo abierto");
        openDaily.HasOpenInterval.Should().BeTrue();
        openDaily.CalculationIssue.Should().Contain("Tramo abierto");
        openDaily.RequiresReview.Should().BeTrue();
    }

    [Fact]
    public void DailyAttendance_Notes_CoversOvertimeStates_WeeklyShortfall_AndAllExitStatuses()
    {
        var shift = Shift.Create("Matutino", new TimeSpan(8, 0, 0), 10, new TimeSpan(8, 0, 0), ShiftType.Matutino);
        var daily = DailyAttendance.Create(Emp, Day, shift, Day.AddHours(8), Day.AddHours(18), overtimeAuthorized: false);
        daily.SetCalculatedOvertime(rawOvertimeMinutes: 120, effectiveOvertimeMinutes: 0, weeklyShortfallMinutes: 30);

        daily.HasUnauthorizedOvertime.Should().BeTrue();
        daily.Notes.Should().Contain(n => n.Contains("Faltaron 30 min"));
        daily.Notes.Should().Contain(n => n.Contains("Tiempo extra no autorizado: 120 min"));

        // Autorización parcial vigente
        var adjPartial = AttendanceAdjustment.Create(Emp, Day, "rh");
        adjPartial.SetOvertimeConfiguration(true, false, "rh", authorizedMinutes: 60, forRawMinutes: 120);
        daily.ApplyAdjustment(adjPartial);
        daily.IsOvertimeAuthorizationOutdated.Should().BeFalse();
        daily.Notes.Should().Contain(n => n.Contains("Tiempo extra autorizado: 60 de 120 min"));

        // Autorización desactualizada cuando cambia el excedente
        daily.SetCalculatedOvertime(rawOvertimeMinutes: 150, effectiveOvertimeMinutes: 0, weeklyShortfallMinutes: 0);
        daily.IsOvertimeAuthorizationOutdated.Should().BeTrue();
        daily.Notes.Should().Contain(n => n.Contains("cambió de 120 a 150 min"));

        // Salidas temporales en todos los estados + comida con y sin excedente
        var eLunch = Guid.NewGuid();
        var ePending = Guid.NewGuid();
        var ePaid = Guid.NewGuid();
        var eUnpaid = Guid.NewGuid();
        var eDismissed = Guid.NewGuid();
        daily.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(eLunch, Day.AddHours(13), Day.AddHours(14), 60, TemporaryExitStatus.Lunch, IsAutomaticLunch: true),
            new TemporaryExit(ePending, Day.AddHours(10), Day.AddHours(10.5), 30, TemporaryExitStatus.Pending),
            new TemporaryExit(ePaid, Day.AddHours(11), Day.AddHours(11.5), 30, TemporaryExitStatus.Pending),
            new TemporaryExit(eUnpaid, Day.AddHours(15), Day.AddHours(15.5), 30, TemporaryExitStatus.Pending),
            new TemporaryExit(eDismissed, Day.AddHours(16), Day.AddHours(16.1), 6, TemporaryExitStatus.Pending)
        }, paidLunchMinutes: 30);

        var adjExits = AttendanceAdjustment.Create(Emp, Day, "rh");
        adjExits.ClassifyExit(ePaid, TemporaryExitStatus.ApprovedPaid, "rh", "Médico");
        adjExits.ClassifyExit(eUnpaid, TemporaryExitStatus.ApprovedUnpaid, "rh", "Personal");
        adjExits.ClassifyExit(eDismissed, TemporaryExitStatus.Dismissed, "rh", "Doble checada");
        daily.ApplyAdjustment(adjExits);

        daily.RequiresReview.Should().BeTrue();
        daily.Notes.Should().Contain(n => n.Contains("Comida de 60 min") && n.Contains("30 min de excedente"));
        daily.Notes.Should().Contain(n => n.Contains("pendiente de clasificar"));
        daily.Notes.Should().Contain(n => n.Contains("permiso con goce"));
        daily.Notes.Should().Contain(n => n.Contains("permiso sin goce"));
        daily.Notes.Should().Contain(n => n.Contains("error de checada"));

        // Comida sin excedente
        var noExcessDaily = DailyAttendance.Create(Emp, Day, shift, Day.AddHours(8), Day.AddHours(17));
        noExcessDaily.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(Guid.NewGuid(), Day.AddHours(13), Day.AddHours(13.5), 30, TemporaryExitStatus.Lunch, IsAutomaticLunch: true)
        }, paidLunchMinutes: 30);
        noExcessDaily.Notes.Should().Contain(n => n.Contains("Comida de 30 min — sin descuento"));
    }

    [Fact]
    public void TemporaryExit_AutomaticStatus_AndIsDeducted()
    {
        var lunch = new TemporaryExit(Guid.NewGuid(), Day.AddHours(13), Day.AddHours(14), 60, TemporaryExitStatus.Lunch, IsAutomaticLunch: true);
        var pending = new TemporaryExit(Guid.NewGuid(), Day.AddHours(10), Day.AddHours(10.5), 30, TemporaryExitStatus.Pending, IsAutomaticLunch: false);
        var paid = pending with { Status = TemporaryExitStatus.ApprovedPaid };
        var unpaid = pending with { Status = TemporaryExitStatus.ApprovedUnpaid };
        var dismissed = pending with { Status = TemporaryExitStatus.Dismissed };

        lunch.AutomaticStatus.Should().Be(TemporaryExitStatus.Lunch);
        pending.AutomaticStatus.Should().Be(TemporaryExitStatus.Pending);
        lunch.IsDeducted.Should().BeFalse();
        pending.IsDeducted.Should().BeTrue();
        paid.IsDeducted.Should().BeFalse();
        unpaid.IsDeducted.Should().BeTrue();
        dismissed.IsDeducted.Should().BeFalse();
    }

    [Fact]
    public void AttendanceAdjustment_AllOverrides_TouchRevision_AndDescribe()
    {
        var createdAt = new DateTime(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
        var adj = AttendanceAdjustment.Create(Emp, Day, "   ", createdAt: createdAt);
        adj.CreatedBy.Should().Be("Sistema");
        adj.CreatedAt.Should().Be(createdAt);
        adj.Revision.Should().Be(0);

        adj.SetRestDayOverride(true, "rh", "Cambio descanso");
        adj.Revision.Should().Be(1);
        adj.ClearRestDayOverride("rh", "Restaurar descanso");
        adj.Revision.Should().Be(2);

        var shiftId = ShiftId.CreateNew();
        adj.SetShiftOverride(shiftId, "rh", "Turno especial");
        adj.Revision.Should().Be(3);
        adj.ClearShiftOverride("rh", "Restaurar turno");
        adj.Revision.Should().Be(4);

        var rec1 = AttendanceRecordId.CreateNew();
        var rec2 = AttendanceRecordId.CreateNew();
        adj.AssignPosition(AttendancePosition.CheckIn, rec1, Day.AddHours(8), "rh", "Manual");
        adj.Revision.Should().Be(5);
        adj.ForceEmptyPosition(AttendancePosition.CheckOut, rec2, "rh", "Vacío forzado");
        adj.Revision.Should().Be(6);

        adj.Describe().Should().Contain("CheckOut=vacío(excluye");
        adj.Describe().Should().Contain("descanso=auto");
        adj.Describe().Should().Contain("turno=auto");
        adj.Describe().Should().Contain("salidaTemporal=auto");
        adj.ExcludedRecordIds().Should().Contain(rec2);
        adj.DecidedRecordIds().Should().Contain(new[] { rec1, rec2 });

        adj.ExcludePunch(rec2, "rh");
        adj.Revision.Should().Be(7);
        adj.Reason.Should().Be("Marcaje excluido");

        adj.ClearPosition(AttendancePosition.CheckIn, "rh", "Limpiar");
        adj.Revision.Should().Be(8);
        adj.Describe().Should().Contain("CheckIn=auto");

        // RestoreAutomatic when not referenced does not bump revision
        var unrelated = AttendanceRecordId.CreateNew();
        adj.RestoreAutomatic(unrelated, "rh").Should().BeFalse();
        adj.Revision.Should().Be(8);

        adj.RestoreAutomatic(rec2, "rh", "Liberado").Should().BeTrue();
        adj.Revision.Should().Be(9);
    }
}
