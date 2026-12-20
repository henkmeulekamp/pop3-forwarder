using Cronos;
using MailKit.Net.Smtp;
using MimeKit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text;

namespace pop3_forwarder;

public class WeeklyDigestService : BackgroundService
{
    // Every Sunday at 10:00 local time
    private static readonly CronExpression Schedule = CronExpression.Parse("0 10 * * 0");

    private readonly SpamRepository _repo;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WeeklyDigestService> _logger;

    public WeeklyDigestService(
        SpamRepository repo,
        IConfiguration configuration,
        ILogger<WeeklyDigestService> logger)
    {
        _repo = repo;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Weekly digest service starting");

        while (!stoppingToken.IsCancellationRequested)
        {
            var next = Schedule.GetNextOccurrence(DateTimeOffset.Now, TimeZoneInfo.Local);
            if (next is null) break;

            var delay = next.Value - DateTimeOffset.Now;
            _logger.LogDebug("Next weekly digest scheduled for {Next}", next.Value.ToString("O"));

            await Task.Delay(delay, stoppingToken);
            if (stoppingToken.IsCancellationRequested) break;

            await SendDigestAsync();
        }

        _logger.LogInformation("Weekly digest service stopping");
    }

    private async Task SendDigestAsync()
    {
        try
        {
            var digestTo = _configuration["SmtpSettings:DigestTo"];
            if (string.IsNullOrWhiteSpace(digestTo))
            {
                _logger.LogDebug("Weekly digest: SmtpSettings:DigestTo not set, skipping");
                return;
            }

            var since = DateTime.UtcNow.AddDays(-7);
            var records = await _repo.GetSinceAsync(since);

            _logger.LogInformation("Weekly digest: {Count} spam emails in the last 7 days", records.Count);

            if (records.Count == 0)
            {
                _logger.LogInformation("Weekly digest: nothing to send");
                return;
            }

            var body = BuildHtml(records);
            await SendAsync($"Weekly spam digest ({records.Count} emails)", body, digestTo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send weekly spam digest");
        }
    }

    private static string BuildHtml(List<SpamRecord> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            <html><body>
            <h2>Weekly spam digest</h2>
            <table border="1" cellpadding="4" cellspacing="0" style="border-collapse:collapse;font-family:monospace;font-size:13px;">
            <tr style="background:#f0f0f0;">
              <th>Received (UTC)</th>
              <th>From</th>
              <th>To</th>
              <th>Subject</th>
              <th>Score</th>
            </tr>
            """);

        foreach (var r in records)
        {
            var subject = r.Subject?.Length > 100 ? r.Subject[..100] + "…" : r.Subject ?? "(no subject)";
            var from = string.IsNullOrEmpty(r.FromName)
                ? r.FromEmail ?? "(unknown)"
                : $"{r.FromName} &lt;{r.FromEmail}&gt;";

            sb.AppendLine($"""
                <tr>
                  <td>{r.ReceivedAt:yyyy-MM-dd HH:mm}</td>
                  <td>{System.Web.HttpUtility.HtmlEncode(from)}</td>
                  <td>{System.Web.HttpUtility.HtmlEncode(r.ToEmail ?? "")}</td>
                  <td>{System.Web.HttpUtility.HtmlEncode(subject)}</td>
                  <td style="text-align:right">{r.SpamScore:F1}</td>
                </tr>
                """);
        }

        sb.AppendLine("</table></body></html>");
        return sb.ToString();
    }

    private async Task SendAsync(string subject, string htmlBody, string digestTo)
    {
        string smtpHost = _configuration["SmtpSettings:Host"]!;
        int smtpPort = int.Parse(_configuration["SmtpSettings:Port"]!);
        bool useSsl = bool.Parse(_configuration["SmtpSettings:UseSsl"]!);
        bool checkCertRev = bool.Parse(_configuration["SmtpSettings:CheckCertificateRevocation"]!);
        string smtpUsername = _configuration["SmtpSettings:Username"]!;
        string smtpPassword = _configuration["SmtpSettings:Password"]!;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("pop3-forwarder", smtpUsername));
        message.To.Add(MailboxAddress.Parse(digestTo));
        message.Subject = subject;
        message.Body = new TextPart("html") { Text = htmlBody };

        using var client = new SmtpClient();
        client.CheckCertificateRevocation = checkCertRev;
        await client.ConnectAsync(smtpHost, smtpPort, useSsl);
        await client.AuthenticateAsync(smtpUsername, smtpPassword);
        await client.SendAsync(message);
        await client.DisconnectAsync(true);

        _logger.LogInformation("Weekly digest sent to {DigestTo}", digestTo);
    }
}
