using AttendanceSystem.WPF.Services;
using FluentAssertions;

namespace AttendanceSystem.WPF.UnitTests.Services;

public class ImportSummaryTests
{
    [Fact]
    public void ToMessage_WithOnlySuccesses_ReturnsSummaryWithoutErrorList()
    {
        var summary = new ImportSummary();
        summary.Success();
        summary.Success();

        summary.Imported.Should().Be(2);
        summary.Failed.Should().Be(0);
        summary.ToMessage().Should().Be("Importación finalizada. Registros importados: 2. Con error: 0.");
    }

    [Fact]
    public void ToMessage_WithErrors_IncludesBulletPointsAndDefaultReason()
    {
        var summary = new ImportSummary();
        summary.Success();
        summary.Fail("Fila 2", "Duplicado");
        summary.Fail("Fila 3", null);

        summary.Imported.Should().Be(1);
        summary.Failed.Should().Be(2);

        var message = summary.ToMessage();
        message.Should().Contain("Registros importados: 1. Con error: 2.");
        message.Should().Contain("• Fila 2: Duplicado");
        message.Should().Contain("• Fila 3: error desconocido");
    }

    [Fact]
    public void ToMessage_WithMoreThan15Errors_TruncatesAndShowsRemainingCount()
    {
        var summary = new ImportSummary();
        for (var i = 1; i <= 18; i++)
            summary.Fail($"Fila {i}", $"Error {i}");

        var message = summary.ToMessage();
        message.Should().Contain("• Fila 15: Error 15");
        message.Should().NotContain("• Fila 16:");
        message.Should().Contain("… y 3 más.");
    }
}
