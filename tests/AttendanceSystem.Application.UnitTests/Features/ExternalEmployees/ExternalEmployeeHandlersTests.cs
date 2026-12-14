using System;
using System.Threading;
using System.Threading.Tasks;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.Features.ExternalEmployees.Commands;
using AttendanceSystem.Application.Features.ExternalEmployees.Queries;
using AttendanceSystem.Domain.Aggregates.BranchAggregate;
using AttendanceSystem.Domain.Aggregates.ExternalEmployeeAggregate;
using AttendanceSystem.Domain.Enumerations;
using AttendanceSystem.Domain.Primitives;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Domain.ValueObjects;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AttendanceSystem.Application.UnitTests.Features.ExternalEmployees;

public class ExternalEmployeeHandlersTests
{
    [Fact]
    public async Task UpdateExternalEmployee_CoversValidationDomainErrorUnexpectedErrorAndSuccess()
    {
        var extRepo = new Mock<IExternalEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var uow = new Mock<IUnitOfWork>();

        var handler = new UpdateExternalEmployeeCommandHandler(
            extRepo.Object, branchRepo.Object, uow.Object,
            NullLogger<UpdateExternalEmployeeCommandHandler>.Instance);

        var extBranch = Branch.Create("E01", "Planta Externa", "Dir 1", isExternal: true);
        var intBranch = Branch.Create("I01", "Planta Interna", "Dir 2", isExternal: false);
        var extEmp = ExternalEmployee.Create(extBranch.Id, "100", "Carlos", "Ruiz", "c@test.com");

        // 1. Not found
        extRepo.Setup(r => r.GetByIdAsync(extEmp.Id, It.IsAny<CancellationToken>())).ReturnsAsync((ExternalEmployee?)null);
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "100", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .Error.Should().Contain("No se encontró");

        // 2. Branch not found
        extRepo.Setup(r => r.GetByIdAsync(extEmp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(extEmp);
        branchRepo.Setup(r => r.GetByIdAsync(extBranch.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Branch?)null);
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "100", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .Error.Should().Contain("No existe la sucursal");

        // 3. Branch not external
        branchRepo.Setup(r => r.GetByIdAsync(intBranch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(intBranch);
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, intBranch.Id.Value.ToString(), "100", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .Error.Should().Contain("no está configurada como sucursal externa");

        // 4. Duplicate employee number
        branchRepo.Setup(r => r.GetByIdAsync(extBranch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(extBranch);
        extRepo.Setup(r => r.ExistsInBranchAsync(extBranch.Id, "200", extEmp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "200", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .Error.Should().Contain("Ya existe otro empleado");

        // 5. DomainException (cannot change employee number)
        extRepo.Setup(r => r.ExistsInBranchAsync(extBranch.Id, "101", extEmp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "101", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .IsFailure.Should().BeTrue();

        // 6. Success
        extRepo.Setup(r => r.ExistsInBranchAsync(extBranch.Id, "100", extEmp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var ok = await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "100", "Carlos", "Ruiz Mod", "new@test.com", "555", "Sup", "Ops", EmployeeStatus.Alta, "C99"), CancellationToken.None);
        ok.IsSuccess.Should().BeTrue();
        ok.Value.EmployeeNumber.Should().Be("100");
        ok.Value.BranchCode.Should().Be("E01");
        ok.Value.CardNumber.Should().Be("C99");
        extRepo.Verify(r => r.Update(extEmp), Times.Once);
        uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        // 7. Unexpected exception
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db err"));
        (await handler.Handle(new UpdateExternalEmployeeCommand(extEmp.Id, extBranch.Id.Value.ToString(), "100", "Carlos", "Ruiz", null, null, null, null, EmployeeStatus.Alta), CancellationToken.None))
            .Error.Should().Contain("Error al actualizar");
    }

    [Fact]
    public async Task GetExternalEmployeeById_NotFoundWithBranchAndWithoutBranch()
    {
        var extRepo = new Mock<IExternalEmployeeRepository>();
        var branchRepo = new Mock<IBranchRepository>();
        var handler = new GetExternalEmployeeByIdQueryHandler(extRepo.Object, branchRepo.Object);

        var branch = Branch.Create("E02", "Sucursal Ext", null, isExternal: true);
        var emp = ExternalEmployee.Create(branch.Id, "50", "Maria", "Lopez", "m@test.com", "123", "Dev", "IT", EmployeeStatus.Alta, "CARD50");

        extRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((ExternalEmployee?)null);
        (await handler.Handle(new GetExternalEmployeeByIdQuery(Guid.NewGuid()), CancellationToken.None)).IsFailure.Should().BeTrue();

        extRepo.Setup(r => r.GetByIdAsync(emp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(emp);
        branchRepo.Setup(r => r.GetByIdAsync(branch.Id, It.IsAny<CancellationToken>())).ReturnsAsync(branch);
        var withBranch = await handler.Handle(new GetExternalEmployeeByIdQuery(emp.Id), CancellationToken.None);
        withBranch.IsSuccess.Should().BeTrue();
        withBranch.Value.BranchCode.Should().Be("E02");
        withBranch.Value.FullName.Should().Be("Maria Lopez");

        branchRepo.Setup(r => r.GetByIdAsync(branch.Id, It.IsAny<CancellationToken>())).ReturnsAsync((Branch?)null);
        var noBranch = await handler.Handle(new GetExternalEmployeeByIdQuery(emp.Id), CancellationToken.None);
        noBranch.IsSuccess.Should().BeTrue();
        noBranch.Value.BranchCode.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteExternalEmployee_NotFoundSuccessDomainErrorAndUnexpectedError()
    {
        var extRepo = new Mock<IExternalEmployeeRepository>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new DeleteExternalEmployeeCommandHandler(extRepo.Object, uow.Object, NullLogger<DeleteExternalEmployeeCommandHandler>.Instance);

        var emp = ExternalEmployee.Create(BranchId.CreateNew(), "77", "Jose", "Diaz");

        extRepo.Setup(r => r.GetByIdAsync(emp.Id, It.IsAny<CancellationToken>())).ReturnsAsync((ExternalEmployee?)null);
        (await handler.Handle(new DeleteExternalEmployeeCommand(emp.Id), CancellationToken.None)).IsFailure.Should().BeTrue();

        extRepo.Setup(r => r.GetByIdAsync(emp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(emp);
        (await handler.Handle(new DeleteExternalEmployeeCommand(emp.Id), CancellationToken.None)).IsSuccess.Should().BeTrue();
        extRepo.Verify(r => r.Delete(emp), Times.Once);

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new DomainException("bloqueado"));
        (await handler.Handle(new DeleteExternalEmployeeCommand(emp.Id), CancellationToken.None)).Error.Should().Be("bloqueado");

        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new Exception("boom"));
        (await handler.Handle(new DeleteExternalEmployeeCommand(emp.Id), CancellationToken.None)).Error.Should().Contain("Error al eliminar");
    }
}
