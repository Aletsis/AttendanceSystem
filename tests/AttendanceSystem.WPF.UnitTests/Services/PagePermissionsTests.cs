using AttendanceSystem.Application.Authorization;
using AttendanceSystem.WPF.Services;
using AttendanceSystem.WPF.Views.Attendance;
using AttendanceSystem.WPF.Views.Backup;
using AttendanceSystem.WPF.Views.Branches;
using AttendanceSystem.WPF.Views.Dashboard;
using AttendanceSystem.WPF.Views.Departments;
using AttendanceSystem.WPF.Views.Devices;
using AttendanceSystem.WPF.Views.Employees;
using AttendanceSystem.WPF.Views.Positions;
using AttendanceSystem.WPF.Views.Reports;
using AttendanceSystem.WPF.Views.Settings;
using AttendanceSystem.WPF.Views.Shifts;
using FluentAssertions;
using Moq;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class PagePermissionsTests
{
    [Theory]
    [InlineData(nameof(EmployeesView), Permissions.EmployeesView)]
    [InlineData(nameof(EmployeeDetailView), Permissions.EmployeesView)]
    [InlineData(nameof(AttendanceView), Permissions.AttendanceView)]
    [InlineData(nameof(PunchLogView), Permissions.AttendanceView)]
    [InlineData(nameof(ReportsView), Permissions.ReportsView)]
    [InlineData(nameof(BranchesView), Permissions.CatalogsView)]
    [InlineData(nameof(DepartmentsView), Permissions.CatalogsView)]
    [InlineData(nameof(PositionsView), Permissions.CatalogsView)]
    [InlineData(nameof(ShiftsView), Permissions.CatalogsView)]
    [InlineData(nameof(DevicesView), Permissions.DevicesDownload)]
    [InlineData(nameof(SettingsView), Permissions.SettingsManage)]
    [InlineData(nameof(BackupView), Permissions.BackupsManage)]
    public void For_ReturnsExpectedPermission(string viewName, string expectedPermission)
    {
        PagePermissions.For(viewName).Should().Be(expectedPermission);
    }

    [Fact]
    public void For_DashboardOrUnknownView_ReturnsNull()
    {
        PagePermissions.For(nameof(DashboardView)).Should().BeNull();
        PagePermissions.For("UnknownView").Should().BeNull();
    }

    [Fact]
    public void CanOpen_RequiresAuthenticationAndMatchingPermission()
    {
        var auth = new Mock<IAuthenticationStateService>();
        auth.SetupGet(a => a.IsAuthenticated).Returns(false);

        auth.Object.CanOpen(nameof(DashboardView)).Should().BeFalse();
        auth.Object.CanOpen(nameof(SettingsView)).Should().BeFalse();

        auth.SetupGet(a => a.IsAuthenticated).Returns(true);
        auth.Setup(a => a.HasPermission(Permissions.SettingsManage)).Returns(false);

        auth.Object.CanOpen(nameof(DashboardView)).Should().BeTrue();
        auth.Object.CanOpen(nameof(SettingsView)).Should().BeFalse();

        auth.Setup(a => a.HasPermission(Permissions.SettingsManage)).Returns(true);
        auth.Object.CanOpen(nameof(SettingsView)).Should().BeTrue();
    }
}
