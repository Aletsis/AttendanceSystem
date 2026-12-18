using AttendanceSystem.Domain.Aggregates.EmployeeAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Xunit;

namespace AttendanceSystem.Domain.UnitTests.Aggregates;

public class CurpValidatorAndEmployeeCurpTests
{
    private readonly EmployeeId _id = EmployeeId.From("EMP-CURP");
    private readonly BranchId _branchId = BranchId.CreateNew();
    private readonly DepartmentId _departmentId = DepartmentId.CreateNew();
    private readonly PositionId _positionId = PositionId.CreateNew();

    private const string ValidCurp1990 = "PELJ900115HDFRNS01";
    private const string ValidCurp2000Leap = "GOMA000229MNEGRL A1"; // invalid with space inside - see tests below
    private const string ValidCurpCorrected = "PELJ900125HDFRNS02";

    [Theory]
    [InlineData("pelj900115hdfrns01", "PELJ900115HDFRNS01")]
    [InlineData("  GOMA000229MNEGRLA1  ", "GOMA000229MNEGRLA1")] // 2000-02-29 es bisiesto (homoclave 'A' = siglo XXI)
    [InlineData("PELJ960229HDFRNS01", "PELJ960229HDFRNS01")] // 1996-02-29 es bisiesto (homoclave '0' = siglo XX)
    [InlineData("LOXA950512XJCMLN09", "LOXA950512XJCMLN09")] // Sexo X aceptado por RENAPO
    public void CurpValidator_ValidCurps_ShouldNormalizeAndPass(string input, string expected)
    {
        CurpValidator.Validate(input, required: true).Should().BeNull();
        CurpValidator.NormalizeAndValidate(input, required: true).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CurpValidator_WhenOptionalAndEmpty_ShouldReturnNull(string? input)
    {
        CurpValidator.Normalize(input).Should().BeNull();
        CurpValidator.Validate(input, required: false).Should().BeNull();
        CurpValidator.NormalizeAndValidate(input, required: false).Should().BeNull();
    }

    [Theory]
    [InlineData(null, "requerida")]
    [InlineData("", "requerida")]
    [InlineData("   ", "requerida")]
    [InlineData("PELJ900115HDFRNS0", "18 caracteres")]
    [InlineData("PELJ900115HDFRNS012", "18 caracteres")]
    [InlineData("PELJ900115HZZRNS01", "formato")] // ZZ no es entidad federativa válida
    [InlineData("PELJ901315HDFRNS01", "formato")] // Mes 13 inválido
    [InlineData("PELJ900230HDFRNS01", "calendario")] // 30 de febrero no existe
    [InlineData("PELJ900431HDFRNS01", "calendario")] // 31 de abril no existe
    [InlineData("PELJ000229HDFRNS01", "calendario")] // 1900-02-29 no fue bisiesto (homoclave dígito '0' = siglo XX)
    [InlineData("GOMA010229MNEGRLA1", "calendario")] // 2001-02-29 no fue bisiesto (homoclave 'A' = siglo XXI)
    public void CurpValidator_InvalidCurps_ShouldReturnClearError(string? input, string expectedFragment)
    {
        var error = CurpValidator.Validate(input, required: true);
        error.Should().NotBeNull();
        error.Should().Contain(expectedFragment);

        Action act = () => CurpValidator.NormalizeAndValidate(input, required: true);
        act.Should().Throw<DomainException>().WithMessage($"*{expectedFragment}*");
    }

    [Fact]
    public void EmployeeUpdate_WithInvalidCurp_ThrowsDomainException()
    {
        var employee = Employee.Create(
            _id, "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino);

        Action act = () => employee.Update(
            "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: "INVALIDA");

        act.Should().Throw<DomainException>().WithMessage("*18 caracteres*");
    }

    [Fact]
    public void Employee_BoundaryValidationsAndAuditHelpers_ShouldBehaveConsistently()
    {
        var maxName = new string('A', 100);
        var tooLongName = new string('A', 101);
        var maxEmail = new string('a', 243) + "@empresa.com"; // 255 chars
        var tooLongEmail = new string('a', 244) + "@empresa.com"; // 256 chars

        var employee = Employee.Create(
            _id, maxName, maxName, maxEmail, "555-0000", new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            restDay: WeekDay.Domingo, curp: ValidCurp1990);

        employee.FirstName.Should().HaveLength(100);
        employee.Email.Should().HaveLength(255);
        employee.IsRestDay(DayOfWeek.Sunday).Should().BeTrue();
        employee.IsRestDay(DayOfWeek.Monday).Should().BeFalse();
        employee.GetEffectiveRestDays().Should().ContainSingle().Which.Should().Be(WeekDay.Domingo);
        Employee.AllowsOvertimeBeforeEntry(ShiftType.Flexible).Should().BeFalse();
        Employee.AllowsOvertimeBeforeEntry(ShiftType.Matutino).Should().BeTrue();

        var createdAt = new DateTime(2025, 2, 1, 10, 0, 0, DateTimeKind.Utc);
        var updatedAt = new DateTime(2025, 2, 2, 12, 0, 0, DateTimeKind.Utc);
        employee.SetCreatedAudit(createdAt, "admin");
        employee.SetUpdatedAudit(updatedAt, "rh");
        employee.SetStatus(EmployeeStatus.Incapacidad);
        employee.CreatedAt.Should().Be(createdAt);
        employee.CreatedBy.Should().Be("admin");
        employee.UpdatedAt.Should().Be(updatedAt);
        employee.UpdatedBy.Should().Be("rh");
        employee.Status.Should().Be(EmployeeStatus.Incapacidad);

        Action longNameAct = () => Employee.Create(
            _id, tooLongName, "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino);
        longNameAct.Should().Throw<DomainException>().WithMessage("*100 caracteres*");

        Action longEmailAct = () => Employee.Create(
            _id, "Juan", "Perez", tooLongEmail, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino);
        longEmailAct.Should().Throw<DomainException>().WithMessage("*255 caracteres*");
    }

    [Fact]
    public void EmployeeCreate_WithValidCurp_NormalizesToUppercase()
    {
        var employee = Employee.Create(
            _id, "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: "  pelj900115hdfrns01 ");

        employee.Curp.Should().Be(ValidCurp1990);
    }

    [Fact]
    public void EmployeeCreate_WithEmptyCurp_ThrowsDomainException()
    {
        Action act = () => Employee.Create(
            _id, "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: "   ");

        act.Should().Throw<DomainException>().WithMessage("*CURP*requerida*");
    }

    [Fact]
    public void EmployeeUpdate_HistoricalEmployeeWithoutCurp_CanSaveWithoutCurpAndLaterAddIt()
    {
        var employee = Employee.Create(
            _id, "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino);

        employee.Curp.Should().BeNull();

        // Editar otros datos sin capturar CURP sigue siendo válido para empleados existentes
        employee.Update(
            "Juan Carlos", "Perez", null, "555-1234", new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: null);
        employee.Curp.Should().BeNull();
        employee.FirstName.Should().Be("Juan Carlos");

        // Luego se captura su CURP
        employee.Update(
            "Juan Carlos", "Perez", null, "555-1234", new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: ValidCurp1990.ToLowerInvariant());
        employee.Curp.Should().Be(ValidCurp1990);
    }

    [Fact]
    public void EmployeeUpdate_WithExistingCurp_AllowsCorrection_BlocksClearingUnlessAllowed()
    {
        var employee = Employee.Create(
            _id, "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: ValidCurp1990);

        // Corregir error humano en la fecha: permitido
        employee.Update(
            "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: ValidCurpCorrected);
        employee.Curp.Should().Be(ValidCurpCorrected);

        // Borrarla sin autorización de administrador: bloqueado
        Action clearDenied = () => employee.Update(
            "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: null, allowClearCurp: false);
        clearDenied.Should().Throw<DomainException>().WithMessage("*No se puede eliminar la CURP*");

        // Liberarla con autorización de administrador: permitido
        employee.Update(
            "Juan", "Perez", null, null, new DateTime(2025, 1, 1),
            Gender.Male, EmployeeStatus.Alta, _branchId, _departmentId, _positionId, ShiftType.Matutino,
            curp: null, allowClearCurp: true);
        employee.Curp.Should().BeNull();
    }
}
