using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Attendance.Queries.GetUnmatchedPunches;
using AttendanceSystem.Application.Features.Automation;
using AttendanceSystem.Application.UnitTests.Features.Attendance.Phase02;
using AttendanceSystem.Domain.Aggregates.DailyAttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.PeriodClosureAggregate;
using AttendanceSystem.Domain.Aggregates.ShiftAggregate;
using AttendanceSystem.Domain.Aggregates.SystemAlertAggregate;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Attendance.PeriodClosure;

public class PeriodClosureQueriesTests
{
    private static readonly DateTime Today = new(2026, 8, 20); // Thursday
    private static readonly DateTime WeekOf3 = new(2026, 8, 3);  // Monday
    private static readonly DateTime WeekOf10 = new(2026, 8, 10); // Monday

    private sealed class FixedToday : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Today.AddHours(1), DateTimeKind.Utc));
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static (
        PeriodClosureHandlers Handlers,
        InMemoryPeriodClosureRepository Closures,
        Mock<IDailyAttendanceRepository> Dailies,
        Mock<ISender> Sender,
        List<SystemAlert> Alerts)
        CreateHandlers()
    {
        var closures = new InMemoryPeriodClosureRepository();
        var config = new Mock<ISystemConfigurationRepository>();
        config.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(SystemConfiguration.CreateDefault());
        var dailies = new Mock<IDailyAttendanceRepository>();
        var sender = new Mock<ISender>();
        var alertStore = new List<SystemAlert>();
        var alertRepo = new Mock<ISystemAlertRepository>();
        alertRepo.Setup(r => r.GetActiveAlertsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => alertStore.Where(a => !a.IsResolved).ToList());
        alertRepo.Setup(r => r.AddAsync(It.IsAny<SystemAlert>(), It.IsAny<CancellationToken>()))
            .Callback<SystemAlert, CancellationToken>((a, _) => alertStore.Add(a)).Returns(Task.CompletedTask);
        var alerts = new OperationalAlerts(alertRepo.Object, Mock.Of<IUnitOfWork>(), Mock.Of<IEmailService>(), NullLogger<OperationalAlerts>.Instance);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.IsAuthenticated).Returns(true);
        currentUser.SetupGet(u => u.UserName).Returns("rh.admin");

        var handlers = new PeriodClosureHandlers(
            closures, config.Object, dailies.Object, Mock.Of<IUnitOfWork>(), sender.Object,
            NullLogger<PeriodClosureHandlers>.Instance, currentUser.Object, new FixedToday(),
            consolidations: null, alerts: alerts);

        return (handlers, closures, dailies, sender, alertStore);
    }

    [Fact]
    public async Task GetPeriodClosures_ReturnsInProgressOpenClosedAndReopenedStates()
    {
        var (handlers, closures, _, _, _) = CreateHandlers();

        // Close week of Aug 3, then close & reopen week of Aug 10
        await handlers.Handle(new ClosePeriodCommand(WeekOf3, WeekOf3.AddDays(6)), CancellationToken.None);
        await handlers.Handle(new ClosePeriodCommand(WeekOf10, WeekOf10.AddDays(6)), CancellationToken.None);
        var aug10 = closures.Items.Single(c => c.StartDate == WeekOf10);
        await handlers.Handle(new ReopenPeriodCommand(aug10.Id, "Ajuste tardío"), CancellationToken.None);

        var rows = await handlers.Handle(new GetPeriodClosuresQuery(Count: 4), CancellationToken.None);

        rows.Should().HaveCount(4);
        rows[0].State.Should().Be(PeriodState.InProgress);
        rows[0].CanClose.Should().BeFalse();

        rows[1].Start.Should().Be(WeekOf10);
        rows[1].State.Should().Be(PeriodState.Open);
        rows[1].LastReopenReason.Should().Be("Ajuste tardío");
        rows[1].CanClose.Should().BeTrue();
        rows[1].AutomaticCloseOn.Should().BeNull(); // Reopened periods don't auto-close

        rows[2].Start.Should().Be(WeekOf3);
        rows[2].State.Should().Be(PeriodState.Closed);
        rows[2].CanReopen.Should().BeTrue();
    }

    [Fact]
    public async Task GetPeriodPendingSummary_CountsIssuesExitsOvertimeAndUnmatched()
    {
        var (handlers, _, dailies, sender, _) = CreateHandlers();

        var d1 = DailyAttendance.Create(EmployeeId.From("E1"), WeekOf10, null, null, null);
        d1.AddCalculationIssue("Sin turno");

        var d2 = DailyAttendance.Create(EmployeeId.From("E2"), WeekOf10, null, null, null);
        d2.ApplyIntermediateAnalysis(new[]
        {
            new TemporaryExit(Guid.NewGuid(), new DateTime(2026, 8, 10, 11, 0, 0), new DateTime(2026, 8, 10, 11, 30, 0), 30, TemporaryExitStatus.Pending)
        }, 0);

        var shift = Shift.Create("Matutino", TimeSpan.FromHours(8), 10, TimeSpan.FromHours(8), Domain.Enumerations.ShiftType.Matutino);
        var d3 = DailyAttendance.Create(EmployeeId.From("E3"), WeekOf10, shift,
            checkIn: new DateTime(2026, 8, 10, 8, 0, 0), checkOut: new DateTime(2026, 8, 10, 19, 0, 0),
            overtimeAuthorized: false);
        d3.SetCalculatedOvertime(rawOvertimeMinutes: 120, effectiveOvertimeMinutes: 0);

        dailies.Setup(r => r.GetByDateRangeAsync(WeekOf10, WeekOf10.AddDays(6), null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DailyAttendance> { d1, d2, d3 });

        sender.Setup(s => s.Send(It.IsAny<GetUnmatchedPunchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UnmatchedPunchDto>
            {
                new("E9", null, UnmatchedPunchKind.NotRegistered, "DEV-1", "Reloj 1", 2, new DateOnly(2026, 8, 10), new DateOnly(2026, 8, 10)),
                new("E9", null, UnmatchedPunchKind.NotRegistered, "DEV-2", "Reloj 2", 1, new DateOnly(2026, 8, 11), new DateOnly(2026, 8, 11)),
                new("E10", "Juan", UnmatchedPunchKind.NotRegistered, "DEV-1", "Reloj 1", 1, new DateOnly(2026, 8, 11), new DateOnly(2026, 8, 11)),
            });

        var summary = await handlers.Handle(new GetPeriodPendingSummaryQuery(WeekOf10, WeekOf10.AddDays(6)), CancellationToken.None);

        summary.DaysWithIssues.Should().Be(1);
        summary.DaysWithPendingExits.Should().Be(1);
        summary.DaysWithUnauthorizedOvertime.Should().Be(1);
        summary.UnmatchedPunchIds.Should().Be(2);
        summary.IsEmpty.Should().BeFalse();

        new PeriodPendingSummaryDto(0, 0, 0, 0).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task GetClosedPeriodsInRange_ReturnsOverlappingActiveClosuresOrdered()
    {
        var (handlers, _, _, _, _) = CreateHandlers();
        await handlers.Handle(new ClosePeriodCommand(WeekOf3, WeekOf3.AddDays(6)), CancellationToken.None);
        await handlers.Handle(new ClosePeriodCommand(WeekOf10, WeekOf10.AddDays(6)), CancellationToken.None);

        var closed = await handlers.Handle(new GetClosedPeriodsInRangeQuery(WeekOf3.AddDays(3), WeekOf10.AddDays(2)), CancellationToken.None);
        closed.Should().HaveCount(2);
        closed[0].Start.Should().Be(WeekOf3);
        closed[1].Start.Should().Be(WeekOf10);
    }

    [Fact]
    public async Task ClosePeriod_SkipsGapRejected_AndReopenNotClosedRejected_AndAutoCloseContinuesFromLastActive()
    {
        var (handlers, closures, _, _, alertStore) = CreateHandlers();
        var weekOfJul27 = WeekOf3.AddDays(-7);

        // Close Jul 27, then try to skip Aug 3 and close Aug 10 -> rejected
        (await handlers.Handle(new ClosePeriodCommand(weekOfJul27, weekOfJul27.AddDays(6)), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await handlers.Handle(new ClosePeriodCommand(WeekOf10, WeekOf10.AddDays(6)), CancellationToken.None)).Error.Should().Contain("anterior");

        // Reopen non-existent closure -> rejected
        (await handlers.Handle(new ReopenPeriodCommand(Guid.NewGuid(), "Motivo"), CancellationToken.None)).Error.Should().Contain("no está cerrado");

        // Auto-close from LastActive (Jul 27) should automatically close Aug 3 and Aug 10 (since Today is Aug 20 > Aug 16 + 3)
        var autoClosed = await handlers.Handle(new AutoClosePeriodsCommand(), CancellationToken.None);
        autoClosed.Should().Be(2);
        closures.Items.Count(c => c.IsActive).Should().Be(3);
    }
}
