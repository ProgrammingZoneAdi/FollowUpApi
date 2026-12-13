using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace FollowUpApi.Domain.Managers;

public sealed class RecoveryDelivery(IConfiguration configuration, IWebHostEnvironment environment)
{
    public string Mode => configuration["Recovery:DeliveryMode"] ?? "Disabled";
    public bool Enabled => Mode is "Smtp" or "TestPickup";

    public void Validate()
    {
        if (Mode == "Disabled") return;
        if (!Enabled) throw new InvalidOperationException("Recovery:DeliveryMode must be Disabled, Smtp or TestPickup.");
        if (Mode == "TestPickup" && !environment.IsDevelopment())
            throw new InvalidOperationException("TestPickup recovery delivery is development-only.");
        if (!Uri.TryCreate(configuration["Recovery:FrontendOrigin"], UriKind.Absolute, out var origin)
            || origin.UserInfo.Length > 0 || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0
            || (origin.Scheme != "https" && !(environment.IsDevelopment() && origin.IsLoopback && origin.Scheme == "http")))
            throw new InvalidOperationException("Recovery:FrontendOrigin must be a trusted HTTPS frontend origin (development localhost HTTP is allowed).");
        if (!environment.IsDevelopment() && origin.IsLoopback) throw new InvalidOperationException("Production recovery cannot use localhost.");
        if (Mode == "Smtp" && (string.IsNullOrWhiteSpace(configuration["Recovery:Smtp:Host"])
            || string.IsNullOrWhiteSpace(configuration["Recovery:Smtp:From"])))
            throw new InvalidOperationException("Configure Recovery:Smtp:Host and From before enabling SMTP.");
    }

    public async Task SendAsync(string email, string purpose, string token, CancellationToken cancellationToken)
    {
        Validate();
        if (!Enabled) throw new InvalidOperationException("Recovery delivery is not configured.");
        var route = purpose == "Reset" ? "reset-password" : "accept-invitation";
        var link = configuration["Recovery:FrontendOrigin"]!.TrimEnd('/') + "/#/" + route + "?token=" + Uri.EscapeDataString(token);
        var subject = purpose == "Reset" ? "Reset your FollowUp password" : "Your FollowUp institute invitation";
        var body = subject + "\n\nOpen this link to continue:\n" + link + "\n\nThis link is temporary and can be used only once. If you did not expect this message, ignore it. Never share this link.";
        if (Mode == "TestPickup")
        {
            // Never under www/wwwroot. This is a labelled test mailbox, not live email.
            var directory = Path.Combine(environment.ContentRootPath, ".local-security-mail");
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, Guid.NewGuid() + ".json"),
                JsonSerializer.Serialize(new { test_delivery_only = true, email, subject, body, created_on = DateTime.UtcNow }), cancellationToken);
            return;
        }
        using var message = new MailMessage(configuration["Recovery:Smtp:From"]!, email, subject, body);
        using var client = new SmtpClient(configuration["Recovery:Smtp:Host"], configuration.GetValue("Recovery:Smtp:Port", 587))
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(configuration["Recovery:Smtp:Username"], configuration["Recovery:Smtp:Password"])
        };
        // STARTTLS and platform certificate validation remain mandatory.
        await client.SendMailAsync(message, cancellationToken);
    }
}
