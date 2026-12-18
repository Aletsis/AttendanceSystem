using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Repositories;
using MediatR;

namespace AttendanceSystem.Application.Features.Attendance.Queries.GetExternalAttendanceLogs;

[RequiresPermission(Permissions.AttendanceView)]
public sealed record GetExternalAttendanceLogsQuery(
    DateTime StartDate,
    DateTime EndDate,
    string? BranchCode = null,
    string? EmployeeSearch = null,
    int? StatusId = null) : IRequest<IReadOnlyList<ExternalAttendanceLogViewDto>>;

public sealed class GetExternalAttendanceLogsQueryHandler
    : IRequestHandler<GetExternalAttendanceLogsQuery, IReadOnlyList<ExternalAttendanceLogViewDto>>
{
    private readonly IExternalAttendanceLogRepository _externalLogRepository;
    private readonly IExternalEmployeeRepository _externalEmployeeRepository;
    private readonly IBranchRepository _branchRepository;
    private readonly IDeviceRepository _deviceRepository;
    private readonly ITimeNormalizer _timeNormalizer;
    private readonly IAuthoritativeTimeZoneResolver _timeZoneResolver;

    public GetExternalAttendanceLogsQueryHandler(
        IExternalAttendanceLogRepository externalLogRepository,
        IExternalEmployeeRepository externalEmployeeRepository,
        IBranchRepository branchRepository,
        IDeviceRepository deviceRepository,
        ITimeNormalizer timeNormalizer,
        IAuthoritativeTimeZoneResolver? timeZoneResolver = null)
    {
        _externalLogRepository = externalLogRepository;
        _externalEmployeeRepository = externalEmployeeRepository;
        _branchRepository = branchRepository;
        _deviceRepository = deviceRepository;
        _timeNormalizer = timeNormalizer;
        _timeZoneResolver = timeZoneResolver ?? DefaultAuthoritativeTimeZoneResolver.Instance;
    }

    public async Task<IReadOnlyList<ExternalAttendanceLogViewDto>> Handle(
        GetExternalAttendanceLogsQuery request,
        CancellationToken cancellationToken)
    {
        var startDay = request.StartDate.Date <= request.EndDate.Date ? request.StartDate.Date : request.EndDate.Date;
        var endDay = request.StartDate.Date <= request.EndDate.Date ? request.EndDate.Date : request.StartDate.Date;

        var tz = await _timeZoneResolver.GetSystemDefaultTimeZoneAsync(cancellationToken);
        var startUtc = _timeNormalizer.ToUtc(DateTime.SpecifyKind(startDay, DateTimeKind.Unspecified), tz);
        var endUtcExclusive = _timeNormalizer.ToUtc(DateTime.SpecifyKind(endDay.AddDays(1), DateTimeKind.Unspecified), tz);

        ExternalLogStatus? statusFilter = null;
        if (request.StatusId.HasValue)
        {
            statusFilter = ExternalLogStatus.FromValue(request.StatusId.Value);
        }

        var logs = await _externalLogRepository.QueryAsync(
            startUtc,
            endUtcExclusive,
            request.BranchCode,
            statusFilter,
            cancellationToken);

        if (logs.Count == 0)
        {
            return Array.Empty<ExternalAttendanceLogViewDto>();
        }

        var branches = await _branchRepository.GetAllAsync(cancellationToken);
        var branchByCode = branches
            .GroupBy(b => b.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var externalEmployees = await _externalEmployeeRepository.GetAllAsync(cancellationToken);
        var codeByBranchId = branches.ToDictionary(b => b.Id, b => b.Code);
        var empByKey = new Dictionary<(string BranchCode, string EmployeeNumber), Domain.Aggregates.ExternalEmployeeAggregate.ExternalEmployee>(
            new BranchEmpKeyComparer());
        foreach (var emp in externalEmployees)
        {
            if (codeByBranchId.TryGetValue(emp.BranchId, out var code))
            {
                empByKey.TryAdd((code, emp.EmployeeNumber), emp);
            }
        }

        var devices = await _deviceRepository.GetAllDevicesAsync(cancellationToken);
        var deviceNameById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
        {
            deviceNameById.TryAdd(d.Id.Value, d.Name);
            if (!string.IsNullOrWhiteSpace(d.HardwareInfo?.SerialNumber))
            {
                deviceNameById.TryAdd(d.HardwareInfo.SerialNumber, d.Name);
            }
        }

        var search = request.EmployeeSearch?.Trim();
        var results = new List<ExternalAttendanceLogViewDto>(logs.Count);

        foreach (var log in logs)
        {
            var branchName = branchByCode.TryGetValue(log.BranchCode, out var branch)
                ? branch.Name
                : log.BranchCode;

            empByKey.TryGetValue((log.BranchCode, log.EmployeeId), out var extEmp);
            var empName = extEmp != null ? extEmp.GetFullName() : "Sin registrar";

            if (!string.IsNullOrWhiteSpace(search))
            {
                var fullClockId = log.BranchCode + log.EmployeeId;
                var matches = log.EmployeeId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                              fullClockId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                              empName.Contains(search, StringComparison.OrdinalIgnoreCase);
                if (!matches) continue;
            }

            var deviceName = !string.IsNullOrWhiteSpace(log.SourceDevice) && deviceNameById.TryGetValue(log.SourceDevice, out var dName)
                ? dName
                : (string.IsNullOrWhiteSpace(log.SourceDevice) ? "—" : log.SourceDevice);

            string verifyMethodName;
            try { verifyMethodName = VerifyMethod.FromValue(log.VerifyMethod).Name; }
            catch { verifyMethodName = log.VerifyMethod.ToString(); }

            var statusName = log.Status.Id switch
            {
                1 => "Pendiente",
                2 => "Transferido",
                3 => "Fallido",
                _ => log.Status.Name
            };

            results.Add(new ExternalAttendanceLogViewDto
            {
                Id = log.Id,
                BranchCode = log.BranchCode,
                BranchName = branchName,
                EmployeeId = log.EmployeeId,
                EmployeeName = empName,
                Department = extEmp?.Department,
                Position = extEmp?.Position,
                CheckTime = _timeNormalizer.ToCivilTime(log.CheckTime, tz),
                VerifyMethod = verifyMethodName,
                DeviceName = deviceName,
                StatusId = log.Status.Id,
                StatusName = statusName,
                RetryCount = log.RetryCount,
                ErrorMessage = log.ErrorMessage,
                TransferredAt = log.TransferredAt.HasValue ? _timeNormalizer.ToCivilTime(log.TransferredAt.Value, tz) : null
            });
        }

        return results;
    }

    private sealed class BranchEmpKeyComparer : IEqualityComparer<(string BranchCode, string EmployeeNumber)>
    {
        public bool Equals((string BranchCode, string EmployeeNumber) x, (string BranchCode, string EmployeeNumber) y) =>
            string.Equals(x.BranchCode, y.BranchCode, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.EmployeeNumber, y.EmployeeNumber, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string BranchCode, string EmployeeNumber) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.BranchCode),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.EmployeeNumber));
    }
}
