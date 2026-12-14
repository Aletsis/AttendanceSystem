using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Domain.Aggregates.SystemConfigurationAggregate;
using AttendanceSystem.Domain.Repositories;
using AttendanceSystem.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AttendanceSystem.Infrastructure.Tests.Services;

public class EmailServicesTests
{
    private static SystemConfiguration CreateSmtpConfig(bool alertsEnabled = true, string? smtpHost = "127.0.0.1", int smtpPort = 1)
    {
        var cfg = SystemConfiguration.CreateDefault();
        cfg.UpdateSettings(
            "Empresa", null, TimeSpan.FromMinutes(10), TimeSpan.FromHours(8),
            false, false, null, false, 8081, "backups", 10,
            alertsEnabled, "abs@test.local,abs2@test.local", "late@test.local", "sys@test.local",
            smtpHost, smtpPort, "sender@test.local", "pwd", false,
            false, null, false, null, null, false);
        return cfg;
    }

    [Fact]
    public async Task SmtpEmailService_SendAlertAsync_ReturnsEarlyWhenDisabledOrMissingConfigOrRecipients()
    {
        var repo = new Mock<ISystemConfigurationRepository>();
        var sut = new SmtpEmailService(repo.Object, NullLogger<SmtpEmailService>.Instance);

        // Null config
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync((SystemConfiguration?)null);
        await sut.SendAlertAsync("S", "B");

        // Alerts disabled
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateSmtpConfig(alertsEnabled: false));
        await sut.SendAlertAsync("S", "B");

        // Missing recipients for level
        var cfg = SystemConfiguration.CreateDefault();
        cfg.UpdateSettings(
            "Empresa", null, TimeSpan.FromMinutes(10), TimeSpan.FromHours(8),
            false, false, null, false, 8081, "backups", 10,
            true, null, null, null,
            "127.0.0.1", 1, "sender@test.local", "pwd", false,
            false, null, false, null, null, false);
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
        await sut.SendAlertAsync("S", "B", AlertLevel.Absence);
        await sut.SendAlertAsync("S", "B", AlertLevel.Late);
        await sut.SendAlertAsync("S", "B", AlertLevel.SystemFailure);
        await sut.SendAlertAsync("S", "B", (AlertLevel)99);
    }

    [Fact]
    public async Task SmtpEmailService_SendAlertAsync_AttemptsSendAndRethrowsOnSmtpFailure()
    {
        var repo = new Mock<ISystemConfigurationRepository>();
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateSmtpConfig());
        var sut = new SmtpEmailService(repo.Object, NullLogger<SmtpEmailService>.Instance);

        var act = () => sut.SendAlertAsync("Subject", "<p>Body</p>", AlertLevel.Absence);
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task SmtpEmailService_SendReportAsync_CoversGuardsAttachmentsAndErrorHandling()
    {
        var repo = new Mock<ISystemConfigurationRepository>();
        var sut = new SmtpEmailService(repo.Object, NullLogger<SmtpEmailService>.Instance);

        // Null config -> early return
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync((SystemConfiguration?)null);
        await sut.SendReportAsync("S", "B", "a@b.com", Array.Empty<(string, byte[])>());

        // Empty recipients -> early return
        repo.Setup(r => r.GetConfigurationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateSmtpConfig());
        await sut.SendReportAsync("S", "B", "", Array.Empty<(string, byte[])>());

        // With attachments (.pdf, .xlsx, .bin) -> builds MailMessage and catches SMTP failure without throwing
        var attachments = new (string Name, byte[] Content)[]
        {
            ("report.pdf", new byte[] { 1, 2, 3 }),
            ("report.xlsx", new byte[] { 4, 5, 6 }),
            ("raw.bin", new byte[] { 7, 8, 9 })
        };

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await sut.SendReportAsync("Report", "<b>Hi</b>", "u1@test.local, u2@test.local", attachments, cts.Token);
    }

    [Fact]
    public async Task SendGridEmailService_CoversMissingApiKey_AndCancelledSendPaths()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        var sutEmpty = new SendGridEmailService(emptyConfig, NullLogger<SendGridEmailService>.Instance);

        await sutEmpty.SendAlertAsync("Alert", "Body");
        await sutEmpty.SendReportAsync("Rep", "Body", "u@test.local", Array.Empty<(string, byte[])>());

        var configured = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SendGrid:ApiKey"] = "SG.fake-key",
                ["SendGrid:FromEmail"] = "from@test.local",
                ["SendGrid:AlertEmail"] = "to@test.local"
            })
            .Build();
        var sut = new SendGridEmailService(configured, NullLogger<SendGridEmailService>.Instance);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await sut.SendAlertAsync("Alert", "Body", AlertLevel.Late, cts.Token);
        await sut.SendReportAsync(
            "Report",
            "Body",
            "a@test.local, b@test.local",
            new (string, byte[])[]
            {
                ("a.pdf", new byte[] { 1 }),
                ("b.xlsx", new byte[] { 2 }),
                ("c.txt", new byte[] { 3 })
            },
            cts.Token);
    }
}
