using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Attendance.Commands.SetDailyRestDayOverride;
using AttendanceSystem.Application.Features.Attendance.Consolidation;
using AttendanceSystem.Application.Features.Attendance.Decisions;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Application.Features.Employees.Queries;
using AttendanceSystem.Application.Features.Roster.Commands.AssignShiftRoster;
using AttendanceSystem.Application.Features.Roster.Commands.GenerateRotationPattern;
using AttendanceSystem.Application.Features.Roster.Queries.GetShiftRoster;
using AttendanceSystem.Application.Features.Shifts.Queries.GetShifts;
using AttendanceSystem.Blazor.Server.Components.Dialogs;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Enumerations;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Dialogs;

public class RosterAndUtilityDialogsTests : BlazorTestBase
{
    [Fact]
    public async Task RosterProjectionDialog_LoadsEditsAndHandlesRangeChips()
    {
        var shiftId = Guid.NewGuid();
        var items = new List<ShiftRosterDto>
        {
            new(Guid.NewGuid(), "E01", "Juan", DateTime.Today, shiftId, "Matutino", ShiftType.Matutino, new TimeSpan(8, 0, 0), new TimeSpan(16, 0, 0), false, "Rotación"),
            new(Guid.NewGuid(), "E01", "Juan", DateTime.Today.AddDays(1), null, null, null, null, null, true, null)
        };
        var shifts = new List<ShiftDto>
        {
            new() { Id = shiftId, Name = "Matutino", StartTime = new TimeSpan(8, 0, 0), EndTime = new TimeSpan(16, 0, 0), ShiftType = ShiftType.Matutino }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftRosterQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(shifts));
        MediatorMock.Setup(m => m.Send(It.IsAny<AssignShiftRosterCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var dRef = await comp.InvokeAsync(() => dialogService.ShowAsync<RosterProjectionDialog>("Proyección",
            new DialogParameters<RosterProjectionDialog>
            {
                { x => x.EmployeeId, "E01" },
                { x => x.EmployeeName, "Juan" },
                { x => x.SchemeName, "3x8" }
            }));

        comp.Markup.Should().Contain("Día de Descanso");
        comp.Markup.Should().Contain("Matutino");

        // Click range chips
        var chips = comp.FindComponents<MudChip<string>>().Where(c => c.Instance.OnClick.HasDelegate).ToList();
        foreach (var chip in chips)
        {
            await comp.InvokeAsync(() => chip.Instance.OnClick.InvokeAsync());
        }

        // Click Edit on first row -> opens RosterDayDialog -> save
        var editTask = comp.InvokeAsync(() => comp.FindComponents<MudIconButton>().First(b => b.Instance.Icon == Icons.Material.Filled.Edit).Find("button").Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        await editTask;
        MediatorMock.Verify(m => m.Send(It.IsAny<AssignShiftRosterCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Close
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
    }

    [Fact]
    public async Task RotationSchemeDialog_CoversPreselectedAndMultiEmployeeSubmit()
    {
        var shifts = new List<ShiftDto>
        {
            new() { Id = Guid.NewGuid(), Name = "Matutino", StartTime = new TimeSpan(6, 0, 0), EndTime = new TimeSpan(14, 0, 0), ShiftType = ShiftType.Matutino },
            new() { Id = Guid.NewGuid(), Name = "Vespertino", StartTime = new TimeSpan(14, 0, 0), EndTime = new TimeSpan(22, 0, 0), ShiftType = ShiftType.Vespertino },
            new() { Id = Guid.NewGuid(), Name = "Nocturno", StartTime = new TimeSpan(22, 0, 0), EndTime = new TimeSpan(6, 0, 0), ShiftType = ShiftType.Nocturno }
        };
        var employees = new List<EmployeeDto>
        {
            new() { Id = "E01", FullName = "Carlos", RestDay = 0, RestDays = new List<int> { 0 } },
            new() { Id = "E02", FullName = "Ana", RestDay = 6 }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetShiftsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<ShiftDto>>.Success(shifts));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllEmployeesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IReadOnlyList<EmployeeDto>>.Success(employees));
        MediatorMock.Setup(m => m.Send(It.IsAny<GenerateRotationPatternCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(90);

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // 1. Preselected employee with 4x3 scheme -> submit
        var ref1 = await comp.InvokeAsync(() => dialogService.ShowAsync<RotationSchemeDialog>("Modificar",
            new DialogParameters<RotationSchemeDialog>
            {
                { x => x.PreselectedEmployeeId, "E01" },
                { x => x.PreselectedEmployeeName, "Carlos" },
                { x => x.InitialSchemeName, "4x3" }
            }));
        comp.Markup.Should().Contain("Modificando esquema para");
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Guardar Esquema")).Click());
        var res1 = await ref1.Result;
        res1!.Canceled.Should().BeFalse();

        // 2. Non-preselected with no selection -> warning, then cancel
        var ref2 = await comp.InvokeAsync(() => dialogService.ShowAsync<RotationSchemeDialog>("Asignar",
            new DialogParameters<RotationSchemeDialog> { { x => x.InitialSchemeName, "24x48" } }));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Generar Roster")).Click());
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cancelar").Click());

        // 3. 2x8 scheme & exception branch
        MediatorMock.Setup(m => m.Send(It.IsAny<GenerateRotationPatternCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Error roster"));
        await comp.InvokeAsync(() => dialogService.ShowAsync<RotationSchemeDialog>("Modificar",
            new DialogParameters<RotationSchemeDialog>
            {
                { x => x.PreselectedEmployeeId, "E02" },
                { x => x.InitialSchemeName, "2x8" }
            }));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Guardar Esquema")).Click());
    }

    [Fact]
    public async Task ReportDetailsDialog_CoversAllReportTypesAndToggleRestDay()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var records = new List<AdvancedReportDetailDto>
        {
            new() { Date = DateTime.Today, ShiftName = "Matutino", CheckIn = "08:15", CheckOut = "16:00", LateMinutes = 15, OvertimeMinutes = 90, WorkedHours = "08:00", DailyAttendanceId = id1, IsRestDay = true },
            new() { Date = DateTime.Today.AddDays(-1), ShiftName = "Matutino", CheckIn = "08:00", CheckOut = "17:00", LateMinutes = 0, OvertimeMinutes = 60, WorkedHours = "09:00", DailyAttendanceId = id2, IsRestDay = false }
        };

        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        // Retardos, HorasExtra, DescansoTrabajado
        foreach (var type in new[] { "Retardos", "HorasExtra", "DescansoTrabajado" })
        {
            await comp.InvokeAsync(() => dialogService.ShowAsync<ReportDetailsDialog>(type,
                new DialogParameters<ReportDetailsDialog> { { x => x.Records, records }, { x => x.ReportType, type } }));
            await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Cerrar")).Click());
        }

        // DescansoErroneo: success toggle + failure toggle (auto-closes)
        MediatorMock.Setup(m => m.Send(It.IsAny<SetDailyRestDayOverrideCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Success(default!));
        var dRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ReportDetailsDialog>("DescansoErroneo",
            new DialogParameters<ReportDetailsDialog> { { x => x.Records, records }, { x => x.ReportType, "DescansoErroneo" } }));

        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Hacer Laborable")).Click());
        comp.Markup.Should().Contain("Actualizado");
        comp.Markup.Should().Contain("Cerrar y actualizar reporte");

        // Failure closes dialog immediately
        MediatorMock.Setup(m => m.Send(It.IsAny<SetDailyRestDayOverrideCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<AttendanceDecisionOutcome>.Failure("Conflicto de concurrencia"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Contains("Hacer Descanso")).Click());
        var res = await dRef.Result;
        res!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task AttendanceHistoryDialog_ShowsEntriesAndEmptyState()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceHistoryQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AttendanceHistoryEntryDto>
            {
                new(DateTime.UtcNow, "admin", "Justificar falta", "Permiso médico", "Falta", "Justificada")
            });
        var histRef1 = await comp.InvokeAsync(() => dialogService.ShowAsync<AttendanceHistoryDialog>("Historial",
            new DialogParameters<AttendanceHistoryDialog>
            {
                { x => x.EmployeeId, "E01" },
                { x => x.EmployeeName, "Juan" },
                { x => x.Date, new DateOnly(2026, 3, 1) }
            }));
        comp.WaitForAssertion(() => comp.Markup.Should().Contain("Justificar falta"));
        await comp.InvokeAsync(() => comp.FindComponents<MudIconButton>().First(b => b.Instance.Icon == Icons.Material.Filled.ExpandMore).Find("button").Click());
        comp.Markup.Should().Contain("Antes:");
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        await histRef1.Result;

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAttendanceHistoryQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<AttendanceHistoryEntryDto>());
        var histRef2 = await comp.InvokeAsync(() => dialogService.ShowAsync<AttendanceHistoryDialog>("Historial",
            new DialogParameters<AttendanceHistoryDialog>
            {
                { x => x.EmployeeId, "E01" },
                { x => x.EmployeeName, "Juan" },
                { x => x.Date, new DateOnly(2026, 3, 2) }
            }));
        comp.WaitForAssertion(() => comp.Markup.Should().Contain("no tiene ajustes manuales"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Cerrar").Click());
        await histRef2.Result;
    }

    [Fact]
    public async Task EffectiveDateDialog_RendersImpactAndReturnsChosenDate()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        var effRef = await comp.InvokeAsync(() => dialogService.ShowAsync<EffectiveDateDialog>("Fecha de vigencia",
            new DialogParameters<EffectiveDateDialog>
            {
                { x => x.Message, "¿Desde cuándo aplica?" },
                { x => x.Impact, (Func<DateTime, Task<RecalculationImpactDto>>)(d => Task.FromResult(new RecalculationImpactDto(3, 10, d, DateTime.Today))) }
            }));
        comp.WaitForAssertion(() => comp.Markup.Should().Contain("Se recalcularán 3 empleado(s)"));
        await comp.InvokeAsync(() => comp.FindAll("button").First(b => b.TextContent.Trim() == "Guardar").Click());
        var effRes = await effRef.Result;
        effRes!.Canceled.Should().BeFalse();
        effRes.Data.Should().Be(DateTime.Today);

        var mockDlgRef = new Mock<IDialogReference>();
        mockDlgRef.SetupGet(r => r.Result).Returns(Task.FromResult<DialogResult?>(DialogResult.Ok(DateTime.Today)));
        var mockDlgSvc = new Mock<IDialogService>();
        mockDlgSvc.Setup(s => s.ShowAsync<EffectiveDateDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(mockDlgRef.Object);
        mockDlgSvc.Setup(s => s.ShowAsync<AttendanceHistoryDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(mockDlgRef.Object);
        var asked = await EffectiveDateDialog.AskAsync(mockDlgSvc.Object, "T", "M", d => Task.FromResult(new RecalculationImpactDto(0, 0, d, d)));
        asked.Should().Be(DateTime.Today);
        await AttendanceHistoryDialog.ShowAsync(mockDlgSvc.Object, "E01", "Juan", new DateOnly(2026, 3, 1));
    }

    [Fact]
    public async Task ManualLogDialog_SubmitsWhenReasonProvided()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        var mlRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ManualLogDialog>("Marcaje Manual",
            new DialogParameters<ManualLogDialog>
            {
                { x => x.Values, new ManualLogDialog.ManualLogCallbackValues("Juan", new DateOnly(2026, 3, 1)) }
            }));
        comp.Find("textarea").Change("Olvidó checar");
        await comp.InvokeAsync(() => comp.FindComponent<MudForm>().Instance.ValidateAsync());
        var mlSaveBtn = comp.FindComponents<MudButton>().First(b => b.Markup.Contains("Guardar"));
        await comp.InvokeAsync(() => mlSaveBtn.Instance.OnClick.InvokeAsync());
        var mlRes = await mlRef.Result;
        mlRes!.Canceled.Should().BeFalse();
    }

    [Fact]
    public async Task ChangeShiftDialog_SubmitsSelectedShift()
    {
        var comp = RenderComponent<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();

        var shiftId = Guid.NewGuid();
        var csRef = await comp.InvokeAsync(() => dialogService.ShowAsync<ChangeShiftDialog>("Cambiar Turno",
            new DialogParameters<ChangeShiftDialog>
            {
                { x => x.Values, new ChangeShiftDialog.ChangeShiftCallbackValues("Juan", new DateOnly(2026, 3, 1)) },
                { x => x.Shifts, new List<ShiftDto> { new() { Id = shiftId, Name = "Vespertino", StartTime = new TimeSpan(14, 0, 0), EndTime = new TimeSpan(22, 0, 0) } } }
            }));
        await comp.InvokeAsync(() => comp.FindComponent<MudSelect<Guid>>().Instance.ValueChanged.InvokeAsync(shiftId));
        var csSaveBtn = comp.FindComponents<MudButton>().First(b => b.Markup.Contains("Guardar"));
        await comp.InvokeAsync(() => csSaveBtn.Instance.OnClick.InvokeAsync());
        var csRes = await csRef.Result;
        csRes!.Canceled.Should().BeFalse();
        csRes.Data.Should().Be(shiftId);
    }
}
