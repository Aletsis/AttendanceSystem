using AttendanceSystem.Domain.Aggregates.DownloadLogAggregate;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class DownloadLogTests
{
    [Fact]
    public void Create_AndMarkAsSuccessful_ShouldPopulateAllProperties()
    {
        var deviceId = DeviceId.From("DEV-01");
        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2026, 1, 31);

        var log = DownloadLog.Create(deviceId, DownloadType.Manual, "user-1", "Admin", from, to);

        log.Id.Value.Should().NotBe(Guid.Empty);
        log.DeviceId.Should().Be(deviceId);
        log.DownloadType.Should().Be(DownloadType.Manual);
        log.InitiatedByUserId.Should().Be("user-1");
        log.InitiatedByUserName.Should().Be("Admin");
        log.FromDate.Should().Be(from);
        log.ToDate.Should().Be(to);
        log.IsSuccessful.Should().BeFalse();
        log.CompletedAt.Should().BeNull();
        log.IsInProgressAt(log.StartedAt.AddMinutes(5)).Should().BeTrue();
        log.IsInProgressAt(log.StartedAt.Add(DownloadLog.AbandonAfter)).Should().BeFalse();

        log.MarkAsSuccessful(totalRecordsDownloaded: 50, newRecordsAdded: 12);

        log.IsSuccessful.Should().BeTrue();
        log.TotalRecordsDownloaded.Should().Be(50);
        log.NewRecordsAdded.Should().Be(12);
        log.CompletedAt.Should().NotBeNull();
        log.DurationMs.Should().BeGreaterThanOrEqualTo(0);
        log.IsInProgressAt(DateTime.UtcNow).Should().BeFalse();
    }

    [Fact]
    public void MarkAsFailed_ShouldRecordErrorAndComplete()
    {
        var log = DownloadLog.Create(DeviceId.From("DEV-02"), DownloadType.Automatic);

        log.MarkAsFailed("Connection refused");

        log.IsSuccessful.Should().BeFalse();
        log.ErrorMessage.Should().Be("Connection refused");
        log.CompletedAt.Should().NotBeNull();
        log.DurationMs.Should().BeGreaterThanOrEqualTo(0);
        log.IsInProgressAt(DateTime.UtcNow).Should().BeFalse();
    }

    [Fact]
    public void DownloadLogId_From_ShouldWrapGuid()
    {
        var guid = Guid.NewGuid();
        var id = DownloadLogId.From(guid);
        id.Value.Should().Be(guid);
    }
}
