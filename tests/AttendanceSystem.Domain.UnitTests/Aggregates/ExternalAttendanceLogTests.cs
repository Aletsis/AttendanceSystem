using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class ExternalAttendanceLogTests
{
    [Fact]
    public void Create_WithValidData_ShouldInitializePendingAndUppercaseBranchCode()
    {
        var checkTime = new DateTime(2026, 6, 15, 8, 30, 0);
        var log = ExternalAttendanceLog.Create("suc-01", "EMP-100", checkTime, 1, 0, "DEV-A");

        log.Id.Should().NotBe(Guid.Empty);
        log.BranchCode.Should().Be("SUC-01");
        log.EmployeeId.Should().Be("EMP-100");
        log.CheckTime.Should().Be(checkTime);
        log.VerifyMethod.Should().Be(1);
        log.CheckType.Should().Be(0);
        log.SourceDevice.Should().Be("DEV-A");
        log.Status.Should().Be(ExternalLogStatus.Pending);
        log.RetryCount.Should().Be(0);
        log.ErrorMessage.Should().BeNull();
        log.TransferredAt.Should().BeNull();
        log.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithEmptyBranchCode_ShouldThrowDomainException(string branchCode)
    {
        var act = () => ExternalAttendanceLog.Create(branchCode, "EMP-100", DateTime.UtcNow, 1, 0);
        act.Should().Throw<DomainException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithEmptyEmployeeId_ShouldThrowDomainException(string employeeId)
    {
        var act = () => ExternalAttendanceLog.Create("SUC-01", employeeId, DateTime.UtcNow, 1, 0);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Lifecycle_Failed_ResetForRetry_AndTransferred_ShouldUpdateState()
    {
        var log = ExternalAttendanceLog.Create("SUC-01", "EMP-100", DateTime.UtcNow, 1, 0);

        log.MarkAsFailed("Timeout");
        log.Status.Should().Be(ExternalLogStatus.Failed);
        log.ErrorMessage.Should().Be("Timeout");
        log.RetryCount.Should().Be(1);

        log.ResetForRetry();
        log.Status.Should().Be(ExternalLogStatus.Pending);

        log.MarkAsTransferred();
        log.Status.Should().Be(ExternalLogStatus.Transferred);
        log.TransferredAt.Should().NotBeNull();
        log.ErrorMessage.Should().BeNull();
    }
}
