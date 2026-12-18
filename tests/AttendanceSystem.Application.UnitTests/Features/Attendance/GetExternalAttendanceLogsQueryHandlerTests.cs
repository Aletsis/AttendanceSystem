using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.Attendance.Queries.GetExternalAttendanceLogs;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.DeviceAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalLogAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using FluentAssertions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.Attendance;

public class GetExternalAttendanceLogsQueryHandlerTests
{
    [Fact]
    public async Task Handle_EnrichesBranchEmployeeDevice_ConvertsCivilTime_AndFiltersBySearch()
    {
        var extBranch = Branch.Create("B01", "Sucursal Norte", "Dir", isExternal: true);
        var extEmp = ExternalEmployee.Create(extBranch.Id, "123", "Carlos", "Mendez", department: "Ventas", position: "Ejecutivo");
        var checkTimeUtc = new DateTime(2026, 12, 17, 15, 30, 0, DateTimeKind.Utc);
        var log1 = ExternalAttendanceLog.Create("B01", "123", checkTimeUtc, VerifyMethod.Fingerprint.Id, CheckType.CheckIn.Id, "DEV-01");
        log1.MarkAsTransferred();
        var log2 = ExternalAttendanceLog.Create("B01", "999", checkTimeUtc.AddHours(1), VerifyMethod.Password.Id, CheckType.CheckOut.Id, "DEV-01");
        log2.MarkAsFailed("Error de red");

        var logRepo = new Mock<IExternalAttendanceLogRepository>();
        logRepo.Setup(r => r.QueryAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), "B01", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { log1, log2 });

        var empRepo = new Mock<IExternalEmployeeRepository>();
        empRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extEmp });

        var branchRepo = new Mock<IBranchRepository>();
        branchRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { extBranch });

        var deviceRepo = new Mock<IDeviceRepository>();
        deviceRepo.Setup(r => r.GetAllDevicesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Device>());

        var timeNormalizer = new Mock<ITimeNormalizer>();
        timeNormalizer.Setup(t => t.ToUtc(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string>((dt, _) => DateTime.SpecifyKind(dt.AddHours(6), DateTimeKind.Utc));
        timeNormalizer.Setup(t => t.ToCivilTime(It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns<DateTime, string>((dt, _) => DateTime.SpecifyKind(dt.AddHours(-6), DateTimeKind.Unspecified));

        var handler = new GetExternalAttendanceLogsQueryHandler(
            logRepo.Object,
            empRepo.Object,
            branchRepo.Object,
            deviceRepo.Object,
            timeNormalizer.Object);

        var all = await handler.Handle(new GetExternalAttendanceLogsQuery(new DateTime(2026, 12, 17), new DateTime(2026, 12, 17), "B01"), CancellationToken.None);
        all.Should().HaveCount(2);
        all[0].BranchName.Should().Be("Sucursal Norte");
        all[0].EmployeeName.Should().Be("Carlos Mendez");
        all[0].CheckTime.Should().Be(new DateTime(2026, 12, 17, 9, 30, 0));
        all[0].StatusName.Should().Be("Transferido");
        all[1].EmployeeName.Should().Be("Sin registrar");
        all[1].StatusName.Should().Be("Fallido");
        all[1].ErrorMessage.Should().Be("Error de red");

        var filtered = await handler.Handle(new GetExternalAttendanceLogsQuery(new DateTime(2026, 12, 17), new DateTime(2026, 12, 17), "B01", "carlos"), CancellationToken.None);
        filtered.Should().ContainSingle(x => x.EmployeeId == "123");
    }
}
