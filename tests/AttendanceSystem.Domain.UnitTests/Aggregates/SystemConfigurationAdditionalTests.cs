using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.Services;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class SystemConfigurationAdditionalTests
{
    [Fact]
    public void UpdateLunchNightLunchDoubleTapCloudSyncTimeZoneAndQuarantinePolicy_ShouldWork()
    {
        var cfg = SystemConfiguration.CreateDefault();

        // UpdateLunchSettings validations & success
        ((Action)(() => cfg.UpdateLunchSettings(new TimeSpan(15, 0, 0), new TimeSpan(14, 0, 0), 30)))
            .Should().Throw<DomainException>();
        ((Action)(() => cfg.UpdateLunchSettings(new TimeSpan(12, 0, 0), new TimeSpan(15, 0, 0), 250)))
            .Should().Throw<DomainException>();

        cfg.UpdateLunchSettings(new TimeSpan(12, 30, 0), new TimeSpan(15, 30, 0), 45);
        cfg.LunchWindowStart.Should().Be(new TimeSpan(12, 30, 0));
        cfg.LunchWindowEnd.Should().Be(new TimeSpan(15, 30, 0));
        cfg.PaidLunchMinutes.Should().Be(45);

        // UpdateNightLunchWindow validations & success
        ((Action)(() => cfg.UpdateNightLunchWindow(new TimeSpan(2, 0, 0), new TimeSpan(2, 0, 0))))
            .Should().Throw<DomainException>();
        cfg.UpdateNightLunchWindow(new TimeSpan(23, 0, 0), new TimeSpan(3, 0, 0));
        cfg.NightLunchWindowStart.Should().Be(new TimeSpan(23, 0, 0));
        cfg.NightLunchWindowEnd.Should().Be(new TimeSpan(3, 0, 0));

        // UpdateDoubleTapMinutes validations & success
        ((Action)(() => cfg.UpdateDoubleTapMinutes(0))).Should().Throw<DomainException>();
        ((Action)(() => cfg.UpdateDoubleTapMinutes(SystemConfiguration.MaxDoubleTapMinutes + 1))).Should().Throw<DomainException>();
        cfg.UpdateDoubleTapMinutes(5);
        cfg.DoubleTapMinutes.Should().Be(5);

        // UpdateQuarantinePolicy
        var defaultPolicy = cfg.QuarantinePolicy;
        defaultPolicy.MinDateDaysBeforeDevice.Should().Be(30);

        var invalidPolicy = new PunchQuarantinePolicy(-1, 5, 60, 30, 10, 1, 2);
        ((Action)(() => cfg.UpdateQuarantinePolicy(invalidPolicy))).Should().Throw<DomainException>();

        var validPolicy = new PunchQuarantinePolicy(45, 10, 90, 45, 15, 2, 3);
        cfg.UpdateQuarantinePolicy(validPolicy);
        cfg.QuarantinePolicy.Should().Be(validPolicy);

        // UpdateCloudSyncSettings
        cfg.UpdateCloudSyncSettings(true, "Server=cloud;Database=att;");
        cfg.IsCloudSyncEnabled.Should().BeTrue();
        cfg.CloudDbConnectionString.Should().Be("Server=cloud;Database=att;");

        // UpdateDefaultTimeZone
        ((Action)(() => cfg.UpdateDefaultTimeZone("  "))).Should().Throw<DomainException>();
        cfg.UpdateDefaultTimeZone("America/Monterrey");
        cfg.DefaultTimeZoneId.Should().Be("America/Monterrey");
    }
}
