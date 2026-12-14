using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Events;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class AttendanceRecordAdditionalTests
{
    [Fact]
    public void Create_WithUtcLocalAndOutOfHours_ShouldNormalizeAndRaiseEvents()
    {
        var emp = EmployeeId.From("EMP-1");
        var dev = DeviceId.From("DEV-1");

        // UTC out-of-hours (03:00)
        var utcRecord = AttendanceRecord.Create(
            emp, dev, new DateTime(2026, 6, 1, 3, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn,
            source: AttendanceRecord.ManualSource);

        utcRecord.IsManual.Should().BeTrue();
        utcRecord.CheckTime.Kind.Should().Be(DateTimeKind.Utc);
        utcRecord.ReceivedAt.Should().NotBeNull();
        utcRecord.DomainEvents.Should().ContainItemsAssignableTo<OutOfHoursCheckDetectedEvent>();

        // Local time
        var localTime = DateTime.SpecifyKind(new DateTime(2026, 6, 1, 10, 0, 0), DateTimeKind.Local);
        var localRecord = AttendanceRecord.Create(emp, dev, localTime, VerifyMethod.RFIDCard, CheckType.CheckOut);
        localRecord.CheckTime.Kind.Should().Be(DateTimeKind.Utc);
        localRecord.OriginalCheckTime.Should().Be(DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified));
    }

    [Fact]
    public void Void_CorrectedCopy_AndManualCapture_ShouldPreserveAuditTrail()
    {
        var emp = EmployeeId.From("EMP-1");
        var dev = DeviceId.From("DEV-1");
        var orig = AttendanceRecord.Create(
            emp, dev, new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc),
            VerifyMethod.FaceRecognition, CheckType.CheckIn,
            workDate: new DateOnly(2026, 6, 1),
            originalCheckTime: new DateTime(2026, 6, 1, 8, 0, 0),
            timeZoneId: "America/Mexico_City",
            source: AttendanceRecord.ManualSource);

        orig.RecordManualCapture("  ", "  Olvido de checada  ", new DateTime(2026, 6, 1, 15, 0, 0, DateTimeKind.Utc));
        orig.RegisteredBy.Should().Be("Sistema");
        orig.Reason.Should().Be("Olvido de checada");
        orig.RegisteredAt.Should().Be(new DateTime(2026, 6, 1, 15, 0, 0, DateTimeKind.Utc));

        // CorrectedCopy rejects non-UTC
        ((Action)(() => orig.CorrectedCopy(new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Unspecified),
            new DateTime(2026, 6, 1, 7, 0, 0), new DateOnly(2026, 6, 1), "America/Mexico_City")))
            .Should().Throw<DomainException>();

        var corrected = orig.CorrectedCopy(
            new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 1, 7, 0, 0),
            new DateOnly(2026, 6, 1),
            "America/Mexico_City");

        corrected.ReplacesRecordId.Should().Be(orig.Id);
        corrected.RegisteredBy.Should().Be("Sistema");
        corrected.Reason.Should().Be("Olvido de checada");

        // Void validation
        ((Action)(() => orig.Void("rh", "  "))).Should().Throw<DomainException>();

        var voidedAt = new DateTime(2026, 6, 2, 10, 0, 0, DateTimeKind.Utc);
        orig.Void(" ", "  Error de zona  ", corrected.Id, voidedAt);
        orig.IsVoided.Should().BeTrue();
        orig.VoidedBy.Should().Be("Sistema");
        orig.VoidReason.Should().Be("Error de zona");
        orig.ReplacedByRecordId.Should().Be(corrected.Id);
        orig.VoidedAt.Should().Be(voidedAt);

        // Double void throws
        ((Action)(() => orig.Void("rh", "again"))).Should().Throw<DomainException>();
    }

    [Fact]
    public void StateTransitions_AndTimeZoneConversion_ShouldWork()
    {
        var record = AttendanceRecord.Create(
            EmployeeId.From("EMP-1"), DeviceId.From("DEV-1"),
            new DateTime(2026, 6, 1, 14, 0, 0, DateTimeKind.Utc),
            VerifyMethod.Fingerprint, CheckType.CheckIn);

        record.MarkAsProcessed();
        record.MarkAsProcessed(); // idempotent
        record.Status.Should().Be(AttendanceStatus.Processed);

        record.SetInferredType(CheckType.CheckOut);
        record.CheckType.Should().Be(CheckType.CheckOut);

        record.MarkAsAnomalous("duplicate");
        record.Status.Should().Be(AttendanceStatus.Anomalous);
        record.DomainEvents.Should().ContainItemsAssignableTo<AttendanceAnomalyDetectedEvent>();

        record.SetTimeZone("America/Mexico_City");
        record.TimeZoneId.Should().Be("America/Mexico_City");

        // Force fallback path in GetCivilTime and GetWorkDate when OriginalCheckTime / WorkDate are null
        record.OriginalCheckTime = null;
        record.WorkDate = null;
        var civil = record.GetCivilTime();
        civil.Hour.Should().Be(8); // 14:00 UTC in Mexico City (UTC-6)
        record.GetWorkDate().Should().Be(new DateOnly(2026, 6, 1));

        // Unknown / equivalent / Windows zone fallback
        record.SetTimeZone("America/Ciudad_Juarez");
        record.GetCivilTime().Should().NotBe(default);

        record.SetTimeZone("Central Standard Time (Mexico)");
        record.GetCivilTime().Should().NotBe(default);

        record.SetTimeZone("Invalid/NonExistent_Zone");
        record.GetCivilTime().Should().NotBe(default);

        record.TimeZoneId = null;
        record.GetCivilTime(null).Should().NotBe(default);
    }
}
