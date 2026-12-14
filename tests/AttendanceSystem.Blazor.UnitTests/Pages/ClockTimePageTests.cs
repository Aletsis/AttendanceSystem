using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Devices.Quarantine;
using AttendanceSystem.Application.Features.Devices.Queries.GetAllDevices;
using AttendanceSystem.Blazor.Server.Components.Pages;
using AttendanceSystem.Blazor.UnitTests.Common;
using AttendanceSystem.Domain.Aggregates.AttendanceAggregate;
using AttendanceSystem.Domain.Enumerations;
using MudBlazor;

namespace AttendanceSystem.Blazor.UnitTests.Pages;

public class ClockTimePageTests : BlazorTestBase
{
    private void SetupClockTimeData(
        List<ClockAlertDto>? alerts = null,
        List<QuarantinedPunchDto>? quarantine = null,
        List<PunchTimeCorrectionDto>? history = null,
        List<DeviceDto>? devices = null)
    {
        alerts ??= new List<ClockAlertDto>
        {
            new(Guid.NewGuid(), AlertType.DeviceClockDrift, "Reloj Norte", DateTime.UtcNow.AddMinutes(-10), "Desfase de 15 min"),
            new(Guid.NewGuid(), AlertType.PunchQuarantined, "Reloj Sur", DateTime.UtcNow.AddMinutes(-5), "Marcaje en el futuro")
        };

        quarantine ??= new List<QuarantinedPunchDto>
        {
            new(Guid.NewGuid(), "101", "Juan Pérez", "dev-1", "Reloj Norte", new DateTime(2026, 3, 1, 8, 0, 0),
                "America/Mexico_City", "Hora adelantada", DateTime.UtcNow, QuarantineStatus.Pending, null, null, null, "ClockAhead", -60),
            new(Guid.NewGuid(), "102", "Ana López", "dev-1", "Reloj Norte", new DateTime(2026, 3, 1, 9, 0, 0),
                "America/Mexico_City", "Liberado", DateTime.UtcNow, QuarantineStatus.Released, new DateTime(2026, 3, 1, 8, 0, 0), "admin", "OK", null, null),
            new(Guid.NewGuid(), "103", "Luis Ruiz", "dev-1", "Reloj Norte", new DateTime(2026, 3, 1, 10, 0, 0),
                "America/Mexico_City", "Descartado", DateTime.UtcNow, QuarantineStatus.Discarded, null, "admin", "Error", null, null)
        };

        history ??= new List<PunchTimeCorrectionDto>
        {
            new(Guid.NewGuid(), "Reloj Norte", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 5), "America/Mexico_City", 1500, "Cambio horario", "admin", DateTime.UtcNow, 12, 1),
            new(Guid.NewGuid(), "Reloj Sur", new DateOnly(2026, 2, 6), new DateOnly(2026, 2, 7), null, -30, "Desfase", "admin", DateTime.UtcNow, 5, 0),
            new(Guid.NewGuid(), "Reloj Este", new DateOnly(2026, 2, 8), new DateOnly(2026, 2, 8), null, 0, "Zona", "admin", DateTime.UtcNow, 2, 0)
        };

        devices ??= new List<DeviceDto>
        {
            new() { DeviceId = "dev-1", Name = "Reloj Norte", IsActive = true },
            new() { DeviceId = "dev-2", Name = "Reloj Sur", IsActive = true }
        };

        MediatorMock.Setup(m => m.Send(It.IsAny<GetAllDevicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<IEnumerable<DeviceDto>>.Success(devices));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetClockAlertsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(alerts);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetQuarantinedPunchesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(quarantine);
        MediatorMock.Setup(m => m.Send(It.IsAny<GetQuarantinedPunchCountQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(quarantine.Count(q => q.Status == QuarantineStatus.Pending));
        MediatorMock.Setup(m => m.Send(It.IsAny<GetPunchTimeCorrectionsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(history);
    }

    [Fact]
    public async Task ClockTime_AlertsAndEmptyStates_ResolveAlertWorks()
    {
        SetupClockTimeData();
        MediatorMock.Setup(m => m.Send(It.IsAny<ResolveClockAlertCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var cut = RenderComponent<ClockTime>();

        cut.Markup.Should().Contain("Hora desfasada");
        cut.Markup.Should().Contain("Cuarentena");

        // Resolve first alert (success)
        var resolveBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Atendida"));
        await cut.InvokeAsync(() => resolveBtn.Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<ResolveClockAlertCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Failure branch
        MediatorMock.Setup(m => m.Send(It.IsAny<ResolveClockAlertCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("No encontrada"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Atendida")).Click());

        // Empty alerts state
        SetupClockTimeData(alerts: new List<ClockAlertDto>(), quarantine: new List<QuarantinedPunchDto>(), history: new List<PunchTimeCorrectionDto>());
        var emptyCut = RenderComponent<ClockTime>();
        emptyCut.Markup.Should().Contain("No hay alertas de reloj pendientes.");
    }

    [Fact]
    public async Task ClockTime_QuarantineTab_BulkReleaseIndividualReleaseDiscardAndFilter()
    {
        SetupClockTimeData();
        MediatorMock.Setup(m => m.Send(It.IsAny<ReleaseQuarantinedPunchesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<BulkReleaseResultDto>.Success(new BulkReleaseResultDto(2, 1, 1, new[] { "Advertencia 1" })));
        MediatorMock.Setup(m => m.Send(It.IsAny<ReleaseQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Success("Liberado correctamente"));
        MediatorMock.Setup(m => m.Send(It.IsAny<DiscardQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var cut = RenderComponent<ClockTime>();

        // Switch to Cuarentena tab
        var qTab = cut.FindAll(".mud-tab").First(t => t.TextContent.Contains("Cuarentena"));
        await cut.InvokeAsync(() => qTab.Click());

        cut.Markup.Should().Contain("Juan Pérez");
        cut.Markup.Should().Contain("Liberado");
        cut.Markup.Should().Contain("Descartado");

        // Fill bulk note to enable bulk release buttons
        var bulkNoteField = cut.FindComponents<MudTextField<string>>().First(f => f.Instance.Label == "Motivo");
        await cut.InvokeAsync(() => bulkNoteField.Instance.ValueChanged.InvokeAsync("Ajuste por corte de luz"));

        // Click "Liberar con la corrección sugerida" (success)
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Liberar con la corrección sugerida")).Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<ReleaseQuarantinedPunchesCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Bulk release with manual offset (failure)
        MediatorMock.Setup(m => m.Send(It.IsAny<ReleaseQuarantinedPunchesCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<BulkReleaseResultDto>.Failure("Error masivo"));
        await cut.InvokeAsync(() => cut.FindComponents<MudTextField<string>>().First(f => f.Instance.Label == "Motivo").Instance.ValueChanged.InvokeAsync("Manual"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Liberar todos con desfase")).Click());

        // Select first row (Pending punch)
        await cut.InvokeAsync(() => cut.FindAll("tbody tr").First().Click());
        cut.Markup.Should().Contain("Liberar con esta hora");

        // Release selected (success)
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Liberar con esta hora")).Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<ReleaseQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        // Select again and test release failure + discard success + discard failure
        await cut.InvokeAsync(() => cut.FindAll("tbody tr").First().Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<ReleaseQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<string>.Failure("Motivo requerido"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Liberar con esta hora")).Click());

        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Descartar").Click());
        MediatorMock.Verify(m => m.Send(It.IsAny<DiscardQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()), Times.Once);

        await cut.InvokeAsync(() => cut.FindAll("tbody tr").First().Click());
        MediatorMock.Setup(m => m.Send(It.IsAny<DiscardQuarantinedPunchCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure("Error al descartar"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Trim() == "Descartar").Click());

        // Change status filter
        var statusSelect = cut.FindComponent<MudSelect<QuarantineStatus?>>();
        await cut.InvokeAsync(() => statusSelect.Instance.ValueChanged.InvokeAsync(null));
    }

    [Fact]
    public async Task ClockTime_CorrectionAndHistoryTabs_PreviewApplyAndRenderHistory()
    {
        SetupClockTimeData();
        var previewResult = new PunchCorrectionResultDto(false, null, new List<PunchCorrectionRowDto>
        {
            new(Guid.NewGuid(), "101", new DateTime(2026, 3, 1, 23, 30, 0), new DateOnly(2026, 3, 1), "America/Mexico_City",
                new DateTime(2026, 3, 2, 0, 30, 0), new DateOnly(2026, 3, 2), "America/Mexico_City", null),
            new(Guid.NewGuid(), "102", new DateTime(2026, 3, 1, 8, 0, 0), new DateOnly(2026, 3, 1), "America/Mexico_City",
                new DateTime(2026, 3, 1, 8, 0, 0), new DateOnly(2026, 3, 1), "America/Mexico_City", "Periodo cerrado")
        });
        var appliedResult = new PunchCorrectionResultDto(true, Guid.NewGuid(), previewResult.Rows);

        MediatorMock.Setup(m => m.Send(It.Is<CorrectDevicePunchTimesCommand>(c => !c.Apply), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PunchCorrectionResultDto>.Success(previewResult));
        MediatorMock.Setup(m => m.Send(It.Is<CorrectDevicePunchTimesCommand>(c => c.Apply), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PunchCorrectionResultDto>.Success(appliedResult));

        var dialogProvider = RenderComponent<MudDialogProvider>();
        var cut = RenderComponent<ClockTime>();

        // Switch to Corregir marcajes tab
        var fixTab = cut.FindAll(".mud-tab").First(t => t.TextContent.Contains("Corregir marcajes"));
        await cut.InvokeAsync(() => fixTab.Click());

        // Click Preview without selecting device/range -> warning branch
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Vista previa")).Click());

        // Select device and date range
        var deviceSelect = cut.FindComponents<MudSelect<string>>().First(s => s.Instance.Label == "Reloj");
        await cut.InvokeAsync(() => deviceSelect.Instance.ValueChanged.InvokeAsync("dev-1"));

        var rangePicker = cut.FindComponent<MudDateRangePicker>();
        await cut.InvokeAsync(() => rangePicker.Instance.DateRangeChanged.InvokeAsync(new DateRange(new DateTime(2026, 3, 1), new DateTime(2026, 3, 5))));

        // Preview success
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Vista previa")).Click());
        cut.Markup.Should().Contain("Vista previa");
        cut.Markup.Should().Contain("Periodo cerrado");

        // ApplyCorrection -> confirm in MudDialogProvider
        var applyTask = cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Aplicar corrección")).Click());
        var confirmBtn = dialogProvider.FindAll("button").First(b => b.TextContent.Trim() == "Aplicar");
        await dialogProvider.InvokeAsync(() => confirmBtn.Click());
        await applyTask;

        cut.Markup.Should().Contain("Corrección aplicada");

        // Preview failure branch
        MediatorMock.Setup(m => m.Send(It.Is<CorrectDevicePunchTimesCommand>(c => !c.Apply), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<PunchCorrectionResultDto>.Failure("Error en vista previa"));
        await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Vista previa")).Click());

        // Switch to Historial tab
        var histTab = cut.FindAll(".mud-tab").First(t => t.TextContent.Contains("Historial"));
        await cut.InvokeAsync(() => histTab.Click());
        cut.Markup.Should().Contain("Cambio horario");
        cut.Markup.Should().Contain("Sin cambio");
    }
}
