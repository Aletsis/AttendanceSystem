using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class EmployeeAuditLogTests
{
    [Fact]
    public void EmployeeAuditLog_Create_ShouldPopulateAndFallbackUserName()
    {
        var empId = EmployeeId.From("EMP-1");
        var ts = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

        var log = EmployeeAuditLog.Create(empId, "Updated", ts, "u1", "  ", "Changed shift", "[]");
        log.Id.Should().NotBe(Guid.Empty);
        log.EmployeeId.Should().Be(empId);
        log.Action.Should().Be("Updated");
        log.Timestamp.Should().Be(ts);
        log.UserId.Should().Be("u1");
        log.UserName.Should().Be("Sistema");
        log.Details.Should().Be("Changed shift");
        log.ChangesJson.Should().Be("[]");

        var fieldChange = new EmployeeAuditFieldChange
        {
            PropertyName = "ShiftType",
            DisplayName = "Tipo de turno",
            OldValue = "Matutino",
            NewValue = "Vespertino"
        };
        fieldChange.PropertyName.Should().Be("ShiftType");
        fieldChange.DisplayName.Should().Be("Tipo de turno");
        fieldChange.OldValue.Should().Be("Matutino");
        fieldChange.NewValue.Should().Be("Vespertino");
    }

    [Fact]
    public void EmployeeFingerprint_Constructor_ShouldSetProperties()
    {
        var fp = new EmployeeFingerprint(3, "BASE64TEMPLATE");

        fp.FingerIndex.Should().Be(3);
        fp.Template.Should().Be("BASE64TEMPLATE");
        fp.EmployeeId.Should().BeNull();
    }
}
