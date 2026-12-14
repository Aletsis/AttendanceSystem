using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Enumerations;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class AdmsCommandTests
{
    [Fact]
    public void Create_SafeCommand_ShouldTrimNormalizeAndAllowRetryLifecycle()
    {
        var dlId = Guid.NewGuid();
        var cmd = AdmsCommand.Create("  sn-123 ", " cmd-1 ", " INFO ", dlId);

        cmd.Id.Should().NotBe(Guid.Empty);
        cmd.SerialNumber.Should().Be("SN-123");
        cmd.CommandId.Should().Be("cmd-1");
        cmd.CommandText.Should().Be("INFO");
        cmd.Status.Should().Be(AdmsCommandStatus.Pending);
        cmd.IsDestructive.Should().BeFalse();
        cmd.DownloadLogId.Should().Be(dlId);
        cmd.RetryCount.Should().Be(0);
        cmd.CanRetryAutomatically().Should().BeFalse();

        cmd.MarkAsSent("cmd-2");
        cmd.CommandId.Should().Be("cmd-2");
        cmd.Status.Should().Be(AdmsCommandStatus.Sent);
        cmd.SentAtUtc.Should().NotBeNull();

        cmd.RecordResult("{\"fw\":\"1.0\"}");
        cmd.ResultPayload.Should().Be("{\"fw\":\"1.0\"}");

        cmd.MarkAsFailed(-1, "timeout");
        cmd.Status.Should().Be(AdmsCommandStatus.Failed);
        cmd.ReturnCode.Should().Be(-1);
        cmd.ErrorMessage.Should().Be("timeout");
        cmd.RetryCount.Should().Be(1);
        cmd.ConfirmedAtUtc.Should().NotBeNull();
        cmd.CanRetryAutomatically().Should().BeTrue();

        cmd.ResetForRetry();
        cmd.Status.Should().Be(AdmsCommandStatus.Pending);
        cmd.SentAtUtc.Should().BeNull();
        cmd.ConfirmedAtUtc.Should().BeNull();

        cmd.MarkAsConfirmed(0);
        cmd.Status.Should().Be(AdmsCommandStatus.Confirmed);
        cmd.ReturnCode.Should().Be(0);
        cmd.ErrorMessage.Should().BeNull();
    }

    [Theory]
    [InlineData("CLEAR ATTLOG")]
    [InlineData("CLEAR LOG")]
    [InlineData("CLEAR DATA")]
    [InlineData("RESET")]
    [InlineData("REBOOT")]
    [InlineData("DATA DELETE USERINFO PIN=1")]
    public void Create_DestructiveCommand_ShouldFlagAsDestructiveAndBlockAutoRetry(string commandText)
    {
        var cmd = AdmsCommand.Create("SN-1", "10", commandText);

        cmd.IsDestructive.Should().BeTrue();
        cmd.MarkAsFailed(-2, "uncertain");
        cmd.CanRetryAutomatically().Should().BeFalse();

        var act = () => cmd.ResetForRetry();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void MarkAsFailed_ThreeTimes_ShouldStopAutoRetry()
    {
        var cmd = AdmsCommand.Create("SN-1", "10", "CHECK");
        cmd.MarkAsFailed(-1, "e1");
        cmd.MarkAsFailed(-1, "e2");
        cmd.MarkAsFailed(-1, "e3");

        cmd.RetryCount.Should().Be(3);
        cmd.CanRetryAutomatically().Should().BeFalse();

        cmd.MarkAsExpired();
        cmd.Status.Should().Be(AdmsCommandStatus.Expired);
        cmd.ErrorMessage.Should().Contain("Expirado");
    }

    [Fact]
    public void Create_AndMarkAsSent_WithInvalidArguments_ShouldThrow()
    {
        ((Action)(() => AdmsCommand.Create("", "1", "INFO"))).Should().Throw<ArgumentException>();
        ((Action)(() => AdmsCommand.Create("SN", "", "INFO"))).Should().Throw<ArgumentException>();
        ((Action)(() => AdmsCommand.Create("SN", "1", ""))).Should().Throw<ArgumentException>();

        var cmd = AdmsCommand.Create("SN", "1", "INFO");
        ((Action)(() => cmd.MarkAsSent(" "))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AdmsIngestionIncident_CreateAndResolve_ShouldHandleNullAndValidValues()
    {
        var incident = AdmsIngestionIncident.Create(" sn-99 ", "raw-line", "parse error");
        incident.Id.Should().NotBe(Guid.Empty);
        incident.SerialNumber.Should().Be("SN-99");
        incident.RawData.Should().Be("raw-line");
        incident.Error.Should().Be("parse error");
        incident.Resolved.Should().BeFalse();

        incident.MarkAsResolved();
        incident.Resolved.Should().BeTrue();

        var fallback = AdmsIngestionIncident.Create(null!, null!, null!);
        fallback.SerialNumber.Should().Be("UNKNOWN");
        fallback.RawData.Should().BeEmpty();
        fallback.Error.Should().NotBeNullOrEmpty();
    }
}
