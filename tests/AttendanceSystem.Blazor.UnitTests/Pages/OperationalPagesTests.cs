using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.PeriodClosure;
using AttendanceSystem.Application.Features.Attendance.Queries.GetLunchBoard;
using AttendanceSystem.Application.Features.Attendance.Queries.GetUnmatchedPunches;
using AttendanceSystem.Application.Features.Branches.Queries.GetBranches;
using AttendanceSystem.Application.Features.Roster.Queries.GetRosterEmployees;
using AttendanceSystem.Application.Features.Users.Commands.ChangeOwnPassword;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class OperationalPagesTests : BlazorTestBase
{
    [Fact]
    public async Task LunchBoard_PopulatedAndFilteredAndErrorAndEmpty_CoversAllStates()
    {
        var now = new DateTime(2026, 3, 10, 14, 0, 0);
        var entries = new List<LunchBoardEntryDto>
        {
            new("101", "Juan Carlos", "Matriz", "TI", "Matutino", "AQID", now.AddMinutes(-15), now, 60, "Reloj 1"),     // Ok
            new("102", "Ana María", "Norte", "Ventas", "Matutino", null, now.AddMinutes(-57), now, 60, "Reloj 2"),      // Near
            new("103", "Pedro Sol", "Norte", null, null, null, now.AddMinutes(-75), now, 60, null),                     // Over (>= 1 hr)
            new("104", "Luis Zero", "Sur", null, null, null, now.AddMinutes(-10), now, 0, null)                         // AllowedMinutes == 0
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetLunchBoardQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(entries);

        var cut = RenderComponent<LunchBoard>();

        cut.Markup.Should().Contain("Juan Carlos");
        cut.Markup.Should().Contain("Ana María");
        cut.Markup.Should().Contain("Excedido por");
        cut.Markup.Should().Contain("Le quedan");

        // Filter by search
        var searchField = cut.FindComponent<MudTextField<string>>();
        await cut.InvokeAsync(() => searchField.Instance.ValueChanged.InvokeAsync("Juan"));
        cut.Markup.Should().Contain("Juan Carlos");
        cut.Markup.Should().NotContain("Pedro Sol");

        // Clear search & filter by branch
        await cut.InvokeAsync(() => searchField.Instance.ValueChanged.InvokeAsync(string.Empty));
        var branchSelect = cut.FindComponent<MudSelect<string>>();
        await cut.InvokeAsync(() => branchSelect.Instance.ValueChanged.InvokeAsync("Norte"));
        cut.Markup.Should().Contain("Ana María");
        cut.Markup.Should().NotContain("Juan Carlos");

        // RefreshNow error branch
        MediatorMock.Setup(m => m.Send(It.IsAny<GetLunchBoardQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("DB timeout"));
        var refreshBtn = cut.FindComponent<MudIconButton>();
        await cut.InvokeAsync(() => refreshBtn.Find("button").Click());

        // Empty state
        MediatorMock.Setup(m => m.Send(It.IsAny<GetLunchBoardQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<LunchBoardEntryDto>());
        var emptyCut = RenderComponent<LunchBoard>();
        emptyCut.Markup.Should().Contain("Nadie está en su comida");

        await cut.Instance.DisposeAsync();
        await emptyCut.Instance.DisposeAsync();
    }

    [Fact]
    public async Task RosterPage_RendersEmployeesFiltersAndHandlesErrors()
    {
        var branchId = Guid.NewGuid();
        MediatorMock.Setup(m => m.Send(It.IsAny<GetBranchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<BranchDto>>.Success(new List<BranchDto>
            {
                new() { Id = branchId, Name = "Sucursal Centro" }
            }));

        var rosterEmployees = new List<RosterEmployeeDto>
        {
            new("E01", "Carlos Ruiz", "Operaciones", "Operador", "Sucursal Centro", branchId, "3x8",
                new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), 365, "Turno 1 (06:00-14:00)", true),
            new("E02", "María Luz", "", "", "", branchId, "4x3",
                null, null, 0, "Descanso", false),
            new("E03", "", "TI", "Dev", "Sucursal Centro", branchId, "24x48",
                null, null, 0, null, false)
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetRosterEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rosterEmployees);

        var cut = RenderComponent<Roster>();

        cut.Markup.Should().Contain("Carlos Ruiz");
        cut.Markup.Should().Contain("Sin proyección generada");
        cut.Markup.Should().Contain("Descanso");

        // Click refresh
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Actualizar")).Click());

        // Trigger error branch
        MediatorMock.Setup(m => m.Send(It.IsAny<GetRosterEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Error roster"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Actualizar")).Click());
    }

    [Fact]
    public async Task PeriodClosuresPage_RendersAllStatesAndClosesAndReopens()
    {
        var closureId = Guid.NewGuid();
        var rows = new List<PeriodClosureRowDto>
        {
            new(new DateTime(2026, 3, 1), new DateTime(2026, 3, 15), PeriodState.InProgress, null, null, null, false, null, null, null, false, false, new DateTime(2026, 3, 20)),
            new(new DateTime(2026, 2, 16), new DateTime(2026, 2, 28), PeriodState.Open, null, null, null, false, "admin", DateTime.UtcNow.AddDays(-1), "Ajuste nómina", true, false, new DateTime(2026, 3, 5)),
            new(new DateTime(2026, 2, 1), new DateTime(2026, 2, 15), PeriodState.Closed, closureId, "admin", DateTime.UtcNow.AddDays(-10), false, null, null, null, false, true, null),
            new(new DateTime(2026, 1, 16), new DateTime(2026, 1, 31), PeriodState.Closed, Guid.NewGuid(), null, DateTime.UtcNow.AddDays(-25), true, null, null, null, false, false, null)
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetPeriodClosuresQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetPeriodPendingSummaryQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PeriodPendingSummaryDto(2, 1, 3, 1));
        MediatorMock.Setup(m => m.Send(It.IsAny<ClosePeriodCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        MediatorMock.Setup(m => m.Send(It.IsAny<ReopenPeriodCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var dialogProvider = RenderComponent<MudDialogProvider>();
        var cut = RenderComponent<PeriodClosures>();

        cut.Markup.Should().Contain("En curso");
        cut.Markup.Should().Contain("Abierto");
        cut.Markup.Should().Contain("Cerrado");
        cut.Markup.Should().Contain("Cierre automático");
        cut.Markup.Should().Contain("Reabierto por admin");

        // Close period (with pending items) -> confirm
        var closeTask = cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        var confirmCloseBtn = dialogProvider.FindAll("button").First(b => b.TextContent.Contains("Cerrar periodo"));
        await dialogProvider.InvokeAsync(() => confirmCloseBtn.Click());
        await closeTask;
        MediatorMock.Verify(m => m.Send(It.IsAny<ClosePeriodCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Close period with empty pending summary & failure result
        MediatorMock.Setup(m => m.Send(It.IsAny<GetPeriodPendingSummaryQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PeriodPendingSummaryDto(0, 0, 0, 0));
        MediatorMock.Setup(m => m.Send(It.IsAny<ClosePeriodCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Ya cerrado"));
        var closeFailTask = cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        var confirmCloseBtn2 = dialogProvider.FindAll("button").First(b => b.TextContent.Contains("Cerrar periodo"));
        await dialogProvider.InvokeAsync(() => confirmCloseBtn2.Click());
        await closeFailTask;

        // Reopen period -> fill ReasonDialog & submit
        var reopenTask = cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Reabrir").Click());
        var reasonField = dialogProvider.FindComponent<MudTextField<string>>();
        await dialogProvider.InvokeAsync(() => reasonField.Instance.ValueChanged.InvokeAsync("Corrección de incapacidades"));
        var acceptReasonBtn = dialogProvider.FindAll("button").First(b => b.TextContent.Contains("Continuar") || b.TextContent.Contains("Aceptar") || b.TextContent.Contains("Confirmar"));
        await dialogProvider.InvokeAsync(() => acceptReasonBtn.Click());
        await reopenTask;
        MediatorMock.Verify(m => m.Send(It.IsAny<ReopenPeriodCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UnmatchedPunchesPage_RendersAllKindsAndEmptyAndNavigates()
    {
        var rows = new List<UnmatchedPunchDto>
        {
            new("901", null, UnmatchedPunchKind.NotRegistered, "Sin registro", "Reloj 1", 4, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 3)),
            new("902", "Juan", UnmatchedPunchKind.BeforeHire, "Antes de alta", "Reloj 1", 2, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2)),
            new("903", "Ana", UnmatchedPunchKind.DuringLeave, "Vacaciones", "Reloj 2", 1, new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 2)),
            new("904", "Luis", UnmatchedPunchKind.ArrivedAfterClosure, "Cerrado", "Reloj 2", 3, new DateOnly(2026, 2, 10), new DateOnly(2026, 2, 12)),
            new("905", "Eva", UnmatchedPunchKind.AfterTermination, "Baja", "Reloj 1", 1, new DateOnly(2026, 3, 5), new DateOnly(2026, 3, 5))
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetUnmatchedPunchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

        var cut = RenderComponent<UnmatchedPunches>();

        cut.Markup.Should().Contain("No registrado");
        cut.Markup.Should().Contain("Antes del ingreso");
        cut.Markup.Should().Contain("Vacaciones / incapacidad");
        cut.Markup.Should().Contain("Periodo cerrado");
        cut.Markup.Should().Contain("Después de la baja");

        // Click "Dar de alta" -> navigates
        var nav = Services.GetRequiredService<NavigationManager>();
        var registerBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Dar de alta"));
        await cut.InvokeAsync(() => registerBtn.Click());
        nav.Uri.Should().Contain("/employees?alta=901");

        // Empty state after clicking Buscar
        MediatorMock.Setup(m => m.Send(It.IsAny<GetUnmatchedPunchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UnmatchedPunchDto>());
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Buscar")).Click());
        cut.Markup.Should().Contain("Todos los marcajes del periodo corresponden a empleados activos.");
    }

    [Fact]
    public async Task ChangePasswordPage_ValidatesAndSubmitsSuccessAndFailure()
    {
        var cut = RenderComponent<ChangePassword>();
        var fields = cut.FindComponents<MudTextField<string>>();

        // Fill mismatching passwords
        await cut.InvokeAsync(() => fields[0].Instance.ValueChanged.InvokeAsync("OldPass1"));
        await cut.InvokeAsync(() => fields[1].Instance.ValueChanged.InvokeAsync("NewPass1"));
        await cut.InvokeAsync(() => fields[2].Instance.ValueChanged.InvokeAsync("Different1"));

        // Now match passwords
        await cut.InvokeAsync(() => fields[2].Instance.ValueChanged.InvokeAsync("NewPass1"));
        var form = cut.FindComponent<MudForm>();
        await cut.InvokeAsync(() => form.Instance.ValidateAsync());

        // Failure case
        MediatorMock.Setup(m => m.Send(It.IsAny<ChangeOwnPasswordCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Contraseña actual incorrecta"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Cambiar contraseña")).Click());

        // Success case -> redirects to Account/Logout
        MediatorMock.Setup(m => m.Send(It.IsAny<ChangeOwnPasswordCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Cambiar contraseña")).Click());

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.Uri.Should().Contain("Account/Logout");
    }
}
