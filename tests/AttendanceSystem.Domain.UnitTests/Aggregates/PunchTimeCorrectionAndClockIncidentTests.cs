using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class PunchTimeCorrectionAndClockIncidentTests
{
    [Fact]
    public void PunchTimeCorrection_CreateApplyAndSkip_ShouldVoidOriginalAndRecordEntry()
    {
        var devId = DeviceId.From("DEV-1");
        var from = new DateOnly(2026, 6, 1);
        var to = new DateOnly(2026, 6, 5);

        // Validation errors
        ((Action)(() => PunchTimeCorrection.Create(devId, to, from, "America/Mexico_City", 0, "reason", "admin")))
            .Should().Throw<DomainException>();
        ((Action)(() => PunchTimeCorrection.Create(devId, from, to, "  ", 0, "reason", "admin")))
            .Should().Throw<DomainException>();
        ((Action)(() => PunchTimeCorrection.Create(devId, from, to, "America/Mexico_City", 0, "  ", "admin")))
            .Should().Throw<DomainException>();

        var correction = PunchTimeCorrection.Create(devId, from, to, " America/Mexico_City ", 60, " Reloj atrasado 1h ", "admin");
        correction.Id.Should().NotBe(Guid.Empty);
        correction.DeviceId.Should().Be(devId);
        correction.FromDate.Should().Be(from);
        correction.ToDate.Should().Be(to);
        correction.TimeZoneId.Should().Be("America/Mexico_City");
        correction.OffsetMinutes.Should().Be(60);
        correction.Reason.Should().Be("Reloj atrasado 1h");
        correction.AppliedBy.Should().Be("admin");
        correction.SkippedCount.Should().Be(0);

        var orig = AttendanceRecord.Create(
            EmployeeId.From("EMP-1"), devId,
            new DateTime(2026, 6, 2, 13, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn,
            workDate: new DateOnly(2026, 6, 2),
            originalCheckTime: new DateTime(2026, 6, 2, 7, 0, 0),
            timeZoneId: "UTC");

        var corrected = correction.Apply(
            orig,
            new DateTime(2026, 6, 2, 14, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 2, 8, 0, 0),
            new DateOnly(2026, 6, 2),
            "America/Mexico_City");

        orig.IsVoided.Should().BeTrue();
        orig.ReplacedByRecordId.Should().Be(corrected.Id);
        correction.Entries.Should().HaveCount(1);

        var entry = correction.Entries[0];
        entry.Id.Should().NotBe(Guid.Empty);
        entry.CorrectionId.Should().Be(correction.Id);
        entry.AttendanceRecordId.Should().Be(orig.Id);
        entry.EmployeeId.Should().Be("EMP-1");
        entry.OldCheckTimeUtc.Should().Be(orig.CheckTime);
        entry.OldCivilTime.Should().Be(orig.OriginalCheckTime);
        entry.OldWorkDate.Should().Be(orig.WorkDate);
        entry.OldTimeZoneId.Should().Be("UTC");
        entry.NewCheckTimeUtc.Should().Be(corrected.CheckTime);
        entry.NewCivilTime.Should().Be(new DateTime(2026, 6, 2, 8, 0, 0));
        entry.NewWorkDate.Should().Be(new DateOnly(2026, 6, 2));
        entry.NewTimeZoneId.Should().Be("America/Mexico_City");
        entry.NewRecordId.Should().Be(corrected.Id);

        correction.Skip();
        correction.SkippedCount.Should().Be(1);
    }

    [Fact]
    public void DeviceClockIncident_CreateContainsAndExtend_ShouldWork()
    {
        var devId = DeviceId.From("DEV-1");
        var t1 = new DateTime(2026, 6, 1, 8, 0, 0);
        var t2 = new DateTime(2026, 6, 1, 10, 0, 0);

        ((Action)(() => DeviceClockIncident.Create(devId, t2, t1, -30, "drift")))
            .Should().Throw<DomainException>();

        var incident = DeviceClockIncident.Create(devId, t1, t2, -30, "Reloj atrasado");
        incident.Id.Should().NotBe(Guid.Empty);
        incident.DeviceId.Should().Be(devId);
        incident.OffsetMinutes.Should().Be(-30);
        incident.Reason.Should().Be("Reloj atrasado");
        incident.DetectedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));

        incident.Contains(new DateTime(2026, 6, 1, 9, 0, 0)).Should().BeTrue();
        incident.Contains(new DateTime(2026, 6, 1, 11, 0, 0)).Should().BeFalse();

        // Shorter ExtendTo does not shrink
        incident.ExtendTo(new DateTime(2026, 6, 1, 9, 30, 0));
        incident.ReportedTo.Should().Be(t2);

        // Later ExtendTo extends
        var t3 = new DateTime(2026, 6, 1, 12, 0, 0);
        incident.ExtendTo(t3);
        incident.ReportedTo.Should().Be(t3);
        incident.Contains(new DateTime(2026, 6, 1, 11, 0, 0)).Should().BeTrue();
    }
}
