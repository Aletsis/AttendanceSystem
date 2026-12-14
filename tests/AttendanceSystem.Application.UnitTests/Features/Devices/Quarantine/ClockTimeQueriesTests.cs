using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Devices.Quarantine;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.SystemAlertAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Devices.Quarantine;

public class ClockTimeQueriesTests
{
    private static (
        ClockTimeQueryHandler Handler,
        Mock<IQuarantinedPunchRepository> Quarantine,
        Mock<IPunchTimeCorrectionRepository> Corrections,
        Mock<ISystemAlertRepository> Alerts,
        Mock<IDeviceRepository> Devices,
        Mock<IEmployeeRepository> Employees,
        Mock<IUnitOfWork> UnitOfWork)
        CreateHandler()
    {
        var quarantine = new Mock<IQuarantinedPunchRepository>();
        var corrections = new Mock<IPunchTimeCorrectionRepository>();
        var alerts = new Mock<ISystemAlertRepository>();
        var devices = new Mock<IDeviceRepository>();
        var employees = new Mock<IEmployeeRepository>();
        var uow = new Mock<IUnitOfWork>();

        devices.Setup(d => d.GetAllDevicesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Device.Create("DEV-1", "Reloj Entrada", "10.0.0.1", 4370) });
        employees.Setup(e => e.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                Employee.Create(EmployeeId.From("E1"), "Ana", "Lopez", "ana@test.com", null,
                    new DateTime(2024, 1, 1), Gender.Female, BranchId.CreateNew(), DepartmentId.CreateNew(), PositionId.CreateNew(),
                    ShiftType.Matutino, null)
            });

        var handler = new ClockTimeQueryHandler(quarantine.Object, corrections.Object, alerts.Object,
            devices.Object, employees.Object, uow.Object);

        return (handler, quarantine, corrections, alerts, devices, employees, uow);
    }

    [Fact]
    public async Task GetQuarantinedPunches_EmptyAndPopulated_MapsNamesAndFallbacks()
    {
        var (handler, quarantine, _, _, _, _, _) = CreateHandler();

        quarantine.Setup(q => q.GetAsync(QuarantineStatus.Pending, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<QuarantinedPunch>());
        (await handler.Handle(new GetQuarantinedPunchesQuery(QuarantineStatus.Pending, 100), CancellationToken.None))
            .Should().BeEmpty();

        var p1 = QuarantinedPunch.Create("E1", DeviceId.From("DEV-1"), new DateTime(2026, 6, 15, 8, 0, 0), "UTC", 1, 0, "ADMS", "desfase", "R1", 60);
        var p2 = QuarantinedPunch.Create("E-UNKNOWN", DeviceId.From("DEV-99"), new DateTime(2026, 6, 15, 9, 0, 0), "UTC", 1, 0, "SDK", "futuro");
        p2.Release(new DateTime(2026, 6, 15, 9, 30, 0), AttendanceRecordId.CreateNew(), "admin", "ok");

        quarantine.Setup(q => q.GetAsync(null, 500, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { p1, p2 });

        var result = await handler.Handle(new GetQuarantinedPunchesQuery(null, 500), CancellationToken.None);

        result.Should().HaveCount(2);
        result[0].EmployeeName.Should().Be("Ana Lopez");
        result[0].DeviceName.Should().Be("Reloj Entrada");
        result[0].ReleasedTime.Should().BeNull();
        result[0].SuggestedOffsetMinutes.Should().Be(60);

        result[1].EmployeeName.Should().Be("(no registrado)");
        result[1].DeviceName.Should().Be("DEV-99");
        result[1].ReleasedTime.Should().Be(new DateTime(2026, 6, 15, 9, 30, 0));
    }

    [Fact]
    public async Task GetQuarantinedPunchCount_DelegatesToRepository()
    {
        var (handler, quarantine, _, _, _, _, _) = CreateHandler();
        quarantine.Setup(q => q.CountAsync(QuarantineStatus.Pending, It.IsAny<CancellationToken>())).ReturnsAsync(7);

        (await handler.Handle(new GetQuarantinedPunchCountQuery(QuarantineStatus.Pending), CancellationToken.None))
            .Should().Be(7);
    }

    [Fact]
    public async Task GetPunchTimeCorrections_MapsDeviceNamesAndCounts()
    {
        var (handler, _, corrections, _, _, _, _) = CreateHandler();
        var c1 = PunchTimeCorrection.Create(DeviceId.From("DEV-1"), new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), "UTC", 60, "Motivo 1", "admin");
        c1.Skip();
        var c2 = PunchTimeCorrection.Create(DeviceId.From("DEV-OTHER"), new DateOnly(2026, 6, 3), new DateOnly(2026, 6, 4), null, -30, "Motivo 2", "rh");

        corrections.Setup(c => c.GetRecentAsync(50, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { c1, c2 });

        var result = await handler.Handle(new GetPunchTimeCorrectionsQuery(50), CancellationToken.None);

        result.Should().HaveCount(2);
        result[0].DeviceName.Should().Be("Reloj Entrada");
        result[0].SkippedCount.Should().Be(1);
        result[1].DeviceName.Should().Be("DEV-OTHER");
    }

    [Fact]
    public async Task GetClockAlerts_FiltersClockTypesAndMapsDeviceNames()
    {
        var (handler, _, _, alerts, _, _, _) = CreateHandler();

        alerts.Setup(a => a.GetActiveAlertsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<SystemAlert>());
        (await handler.Handle(new GetClockAlertsQuery(), CancellationToken.None)).Should().BeEmpty();

        var drift = SystemAlert.Create(AlertType.DeviceClockDrift, "DEV-1", "Reloj atrasado");
        var quarantined = SystemAlert.Create(AlertType.PunchQuarantined, null, "Marcaje en cuarentena");
        var unrelated = SystemAlert.Create(AlertType.DeviceOffline, "DEV-1", "Desconectado");

        alerts.Setup(a => a.GetActiveAlertsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { drift, quarantined, unrelated });

        var result = await handler.Handle(new GetClockAlertsQuery(), CancellationToken.None);

        result.Should().HaveCount(2);
        result.Should().Contain(a => a.Type == AlertType.DeviceClockDrift && a.DeviceName == "Reloj Entrada");
        result.Should().Contain(a => a.Type == AlertType.PunchQuarantined && a.DeviceName == "-");
    }

    [Fact]
    public async Task ResolveClockAlert_NotFoundAndSuccess()
    {
        var (handler, _, _, alerts, _, _, uow) = CreateHandler();
        var alert = SystemAlert.Create(AlertType.DeviceClockDrift, "DEV-1", "Reloj atrasado");

        alerts.Setup(a => a.GetActiveAlertsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { alert });

        (await handler.Handle(new ResolveClockAlertCommand(Guid.NewGuid()), CancellationToken.None))
            .IsFailure.Should().BeTrue();

        var res = await handler.Handle(new ResolveClockAlertCommand(alert.Id.Value), CancellationToken.None);
        res.IsSuccess.Should().BeTrue();
        alert.IsResolved.Should().BeTrue();
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
