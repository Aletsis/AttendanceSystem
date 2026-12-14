using AttendanceSystem.Domain.Enumerations;
using FluentAssertions;

namespace AttendanceSystem.Domain.UnitTests.Enumerations;

public class DevicePrivilegeMapperAdditionalTests
{
    [Fact]
    public void GetSupportedPrivileges_ForUnknownBrand_ShouldReturnDefaultOptions()
    {
        var unknown = (DeviceBrand)999;
        var privileges = DevicePrivilegeMapper.GetSupportedPrivileges(unknown);

        privileges.Should().HaveCount(2);
        privileges.Select(p => p.Value).Should().ContainInOrder(DevicePrivilege.User, DevicePrivilege.Admin);
    }

    [Theory]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, DevicePrivilege.User, 0)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, DevicePrivilege.Registrar, 0)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, DevicePrivilege.Admin, 2)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, DevicePrivilege.SuperAdmin, 2)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, DevicePrivilege.User, 0)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, DevicePrivilege.Registrar, 1)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, DevicePrivilege.Admin, 2)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, DevicePrivilege.SuperAdmin, 3)]
    [InlineData((DeviceBrand)999, DeviceDownloadMethod.Sdk, DevicePrivilege.Admin, 2)]
    public void MapToProtocolValue_ShouldCoverAllBrandsAndMethods(
        DeviceBrand brand,
        DeviceDownloadMethod method,
        DevicePrivilege privilege,
        int expected)
    {
        DevicePrivilegeMapper.MapToProtocolValue(brand, method, privilege).Should().Be(expected);
    }

    [Theory]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, 0, DevicePrivilege.User)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, 1, DevicePrivilege.User)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, 2, DevicePrivilege.Admin)]
    [InlineData(DeviceBrand.Hikvision, DeviceDownloadMethod.Sdk, 14, DevicePrivilege.Admin)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, 0, DevicePrivilege.User)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, 1, DevicePrivilege.Registrar)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, 2, DevicePrivilege.Admin)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, 3, DevicePrivilege.SuperAdmin)]
    [InlineData(DeviceBrand.ZKTeco, DeviceDownloadMethod.Sdk, 14, DevicePrivilege.SuperAdmin)]
    [InlineData((DeviceBrand)999, DeviceDownloadMethod.Sdk, 0, DevicePrivilege.User)]
    [InlineData((DeviceBrand)999, DeviceDownloadMethod.Sdk, 2, DevicePrivilege.Admin)]
    public void MapFromProtocolValue_ShouldCoverAllBrandsAndMethods(
        DeviceBrand brand,
        DeviceDownloadMethod method,
        int protocolValue,
        DevicePrivilege expected)
    {
        DevicePrivilegeMapper.MapFromProtocolValue(brand, method, protocolValue).Should().Be(expected);
    }

    [Fact]
    public void GetDisplayName_ShouldReturnMatchingOrFallbackName()
    {
        DevicePrivilegeMapper.GetDisplayName(DeviceBrand.Hikvision, DevicePrivilege.SuperAdmin)
            .Should().Be("Administrador");
        DevicePrivilegeMapper.GetDisplayName(DeviceBrand.ZKTeco, DevicePrivilege.Registrar, DeviceDownloadMethod.Adms)
            .Should().Be("Registrador");
        DevicePrivilegeMapper.GetDisplayName((DeviceBrand)999, DevicePrivilege.SuperAdmin)
            .Should().Be(DevicePrivilege.SuperAdmin.ToString());
    }
}
