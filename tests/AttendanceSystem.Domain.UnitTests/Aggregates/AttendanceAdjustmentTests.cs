using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class AttendanceAdjustmentTests
{
    [Fact]
    public void PositionOverrides_AssignForceEmptyClearRestoreAndDescribe_ShouldWork()
    {
        var empId = EmployeeId.From("EMP-1");
        var date = new DateTime(2026, 6, 10, 14, 0, 0);
        var adj = AttendanceAdjustment.Create(empId, date, "  ", "init");

        adj.CreatedBy.Should().Be("Sistema");
        adj.Date.Should().Be(new DateTime(2026, 6, 10));
        adj.Revision.Should().Be(0);

        var r1 = AttendanceRecordId.CreateNew();
        var r2 = AttendanceRecordId.CreateNew();
        var r3 = AttendanceRecordId.CreateNew();
        var r4 = AttendanceRecordId.CreateNew();
        var r5 = AttendanceRecordId.CreateNew();
        var t1 = new DateTime(2026, 6, 10, 8, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);
        var t3 = new DateTime(2026, 6, 10, 13, 0, 0, DateTimeKind.Utc);
        var t4 = new DateTime(2026, 6, 10, 17, 0, 0, DateTimeKind.Utc);

        adj.SetCheckIn(r1, t1, "rh");
        adj.SetBlock1CheckOut(r2, t2, "rh");
        adj.SetBlock2CheckIn(r3, t3, "rh");
        adj.SetCheckOut(r4, t4, "rh");

        adj.OverrideKind(AttendancePosition.CheckIn).Should().Be(PositionOverrideKind.Assigned);
        adj.OverrideRecord(AttendancePosition.CheckIn).Should().Be(r1);
        adj.OverrideTime(AttendancePosition.CheckIn).Should().Be(t1);
        adj.OverrideTime(AttendancePosition.Block1CheckOut).Should().Be(t2);
        adj.OverrideTime(AttendancePosition.Block2CheckIn).Should().Be(t3);
        adj.OverrideTime(AttendancePosition.CheckOut).Should().Be(t4);

        // Moving r1 to CheckOut clears CheckIn
        adj.AssignPosition(AttendancePosition.CheckOut, r1, t4, "rh");
        adj.OverrideKind(AttendancePosition.CheckIn).Should().Be(PositionOverrideKind.None);
        adj.OverrideRecord(AttendancePosition.CheckOut).Should().Be(r1);

        // ForceEmpty on Block1CheckOut removing r1 clears CheckOut first
        adj.ForceEmptyPosition(AttendancePosition.Block1CheckOut, r1, "rh");
        adj.OverrideKind(AttendancePosition.CheckOut).Should().Be(PositionOverrideKind.None);
        adj.OverrideKind(AttendancePosition.Block1CheckOut).Should().Be(PositionOverrideKind.ForcedEmpty);

        // Exclude intermediate punch
        adj.ExcludePunch(r5, "rh").Should().BeTrue();
        adj.ExcludePunch(r5, "rh").Should().BeFalse();

        adj.DecidedRecordIds().Should().Contain(new[] { r1, r3, r5 });
        adj.ExcludedRecordIds().Should().Contain(new[] { r1, r5 });

        var desc = adj.Describe();
        desc.Should().Contain("Block1CheckOut=vacío");
        desc.Should().Contain("Block2CheckIn=asignado:");

        // ClearPosition
        adj.ClearPosition(AttendancePosition.Block2CheckIn, "rh");
        adj.OverrideKind(AttendancePosition.Block2CheckIn).Should().Be(PositionOverrideKind.None);

        // RestoreAutomatic
        adj.RestoreAutomatic(r1, "rh").Should().BeTrue();
        adj.RestoreAutomatic(r5, "rh").Should().BeTrue();
        adj.RestoreAutomatic(r5, "rh").Should().BeFalse();
    }

    [Fact]
    public void Overrides_RestDayShiftTemporaryExitOvertimeAndReplaceRecord_ShouldWork()
    {
        var empId = EmployeeId.From("EMP-2");
        var date = new DateTime(2026, 6, 11);
        var shiftId = ShiftId.CreateNew();
        var adj = AttendanceAdjustment.Create(empId, date, "admin", "base");

        adj.SetRestDayOverride(true, "admin");
        adj.IsRestDayOverride.Should().BeTrue();
        adj.ClearRestDayOverride("admin");
        adj.IsRestDayOverride.Should().BeNull();

        adj.SetShiftOverride(shiftId, "admin");
        adj.ShiftIdOverride.Should().Be(shiftId);
        adj.ClearShiftOverride("admin");
        adj.ShiftIdOverride.Should().BeNull();

        adj.SetTemporaryExitClassification(TemporaryExitStatus.ApprovedPaid, "médico", "admin");
        adj.TemporaryExitStatus.Should().Be(TemporaryExitStatus.ApprovedPaid);
        adj.TemporaryExitNote.Should().Be("médico");
        adj.ClearTemporaryExitClassification("admin");
        adj.TemporaryExitStatus.Should().BeNull();

        var exitId = AttendanceRecordId.CreateNew();
        adj.ClassifyExit(exitId.Value, TemporaryExitStatus.ApprovedUnpaid, "admin", "personal");
        adj.ExitClassifications.Should().ContainKey(exitId.Value);

        // Overtime config validation
        ((Action)(() => adj.SetOvertimeConfiguration(true, false, "admin", authorizedMinutes: 30, forRawMinutes: null)))
            .Should().Throw<DomainException>();
        ((Action)(() => adj.SetOvertimeConfiguration(false, false, "admin", authorizedMinutes: 30, forRawMinutes: 60)))
            .Should().Throw<DomainException>();

        adj.SetOvertimeConfiguration(true, true, "admin", authorizedMinutes: 60, forRawMinutes: 75);
        adj.OvertimeAuthorizedOverride.Should().BeTrue();
        adj.CalculateOvertimeBeforeEntryOverride.Should().BeTrue();
        adj.AuthorizedOvertimeMinutes.Should().Be(60);
        adj.AuthorizedOvertimeForRawMinutes.Should().Be(75);
        adj.Describe().Should().Contain("extrasMinutos=60/75");

        adj.ClearOvertimeConfiguration("admin");
        adj.OvertimeAuthorizedOverride.Should().BeNull();

        // ReplaceRecord across position, excluded, and exit classifications
        var origPos = AttendanceRecordId.CreateNew();
        var origExcl = AttendanceRecordId.CreateNew();
        var replPos = AttendanceRecordId.CreateNew();
        var replExcl = AttendanceRecordId.CreateNew();
        var replExit = AttendanceRecordId.CreateNew();
        var newTime = new DateTime(2026, 6, 11, 8, 5, 0, DateTimeKind.Utc);

        adj.SetCheckIn(origPos, new DateTime(2026, 6, 11, 8, 0, 0, DateTimeKind.Utc), "admin");
        adj.ExcludePunch(origExcl, "admin");

        adj.ReplaceRecord(origPos, replPos, newTime, "admin").Should().BeTrue();
        adj.CheckInRecordId.Should().Be(replPos);
        adj.CheckInTimeOverride.Should().Be(newTime);

        adj.ReplaceRecord(origExcl, replExcl, newTime, "admin").Should().BeTrue();
        adj.ExcludedPunches.Should().Contain(replExcl.Value);

        adj.ReplaceRecord(exitId, replExit, newTime, "admin").Should().BeTrue();
        adj.ExitClassifications.Should().ContainKey(replExit.Value);

        // Remove exit classification
        adj.ClassifyExit(replExit.Value, null, "  ");
        adj.ExitClassifications.Should().NotContainKey(replExit.Value);
        adj.UpdatedBy.Should().Be("Sistema");

        // ReplaceRecord when not referenced returns false
        adj.ReplaceRecord(AttendanceRecordId.CreateNew(), AttendanceRecordId.CreateNew(), newTime, "admin").Should().BeFalse();
    }

    [Fact]
    public void AttendanceAdjustmentHistory_RecordAndEvent_ShouldPopulateAuditFields()
    {
        var empId = EmployeeId.From("EMP-3");
        var date = new DateTime(2026, 6, 12);
        var adj = AttendanceAdjustment.Create(empId, date, "rh");
        var before = adj.Describe();
        adj.SetRestDayOverride(true, "rh");

        var hist = AttendanceAdjustmentHistory.Record(adj, "SetRestDay", before, "descanso", "  ");
        hist.Id.Should().NotBe(Guid.Empty);
        hist.AdjustmentId.Should().Be(adj.Id);
        hist.EmployeeId.Should().Be(empId);
        hist.Date.Should().Be(date);
        hist.Revision.Should().Be(1);
        hist.Action.Should().Be("SetRestDay");
        hist.Before.Should().Be(before);
        hist.After.Should().Contain("descanso=True");
        hist.Reason.Should().Be("descanso");
        hist.ChangedBy.Should().Be("Sistema");

        var evTime = new DateTime(2026, 6, 12, 10, 0, 0, DateTimeKind.Utc);
        var ev = AttendanceAdjustmentHistory.Event(empId, date.AddHours(5), "ManualPunchAdded", "none", "08:00", "olvido", "admin", evTime);
        ev.AdjustmentId.Should().Be(Guid.Empty);
        ev.Revision.Should().Be(0);
        ev.Date.Should().Be(date);
        ev.Action.Should().Be("ManualPunchAdded");
        ev.Before.Should().Be("none");
        ev.After.Should().Be("08:00");
        ev.Reason.Should().Be("olvido");
        ev.ChangedBy.Should().Be("admin");
        ev.ChangedAt.Should().Be(evTime);
    }

    [Fact]
    public void AttendanceConsolidationRequest_CreateAndClaim_ShouldInitializeProperly()
    {
        var empId = EmployeeId.From("EMP-4");
        var requestedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc);
        var req = AttendanceConsolidationRequest.Create(
            empId,
            new DateTime(2026, 5, 1, 12, 0, 0),
            new DateTime(2026, 5, 15, 18, 0, 0),
            requestedAt);

        req.Id.Should().NotBe(Guid.Empty);
        req.EmployeeId.Should().Be(empId);
        req.StartDate.Should().Be(new DateTime(2026, 5, 1));
        req.EndDate.Should().Be(new DateTime(2026, 5, 15));
        req.Status.Should().Be(ConsolidationStatus.Pending);
        req.IsActive.Should().BeTrue();
        req.RequestedAt.Should().Be(requestedAt);
        req.LastRequestedAt.Should().Be(requestedAt);
        req.Version.Should().Be(1);
        req.RetryCount.Should().Be(0);
        req.ClaimedBy.Should().BeNull();
        req.LeaseExpiresAt.Should().BeNull();
        req.ClaimedVersion.Should().BeNull();
        req.NextAttemptAt.Should().BeNull();
        req.ProcessedAt.Should().BeNull();
        req.ErrorMessage.Should().BeNull();

        var claim = new ConsolidationClaim(req.Id, empId, req.StartDate, req.EndDate, req.Version, 1);
        claim.Id.Should().Be(req.Id);
        claim.EmployeeId.Should().Be(empId);
        claim.StartDate.Should().Be(req.StartDate);
        claim.EndDate.Should().Be(req.EndDate);
        claim.Version.Should().Be(1);
        claim.Attempts.Should().Be(1);
    }
}
