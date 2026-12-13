using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WebPush;

namespace FollowUpApi.Features.Reminders;

public record BrowserSubscription(string Endpoint, string P256dh, string Auth);
public record PushResult(string State, string Detail);
public interface IPushTransport
{
    bool Ready { get; }
    string PublicKey { get; }
    string SetupMessage { get; }
    Task<PushResult> Send(BrowserSubscription subscription, string receipt, CancellationToken ct);
}

public sealed class WebPushTransport(IConfiguration config, IHttpClientFactory clients) : IPushTransport
{
    public string PublicKey => config["Reminders:Push:PublicKey"] ?? "";
    public bool Ready => config.GetValue<bool>("Reminders:Push:Enabled") && Decode(PublicKey).Length == 65
        && Decode(config["Reminders:Push:PrivateKey"]).Length == 32
        && Uri.TryCreate(config["Reminders:PublicApiBaseUrl"], UriKind.Absolute, out var uri) && uri.Scheme == "https"
        && (config["Reminders:Push:Subject"] ?? "").StartsWith("mailto:", StringComparison.Ordinal);
    public string SetupMessage => Ready ? "Web push configured; delivery still depends on browser permission and subscription."
        : "Push setup required: enable push and configure server-side VAPID keys, mailto subject and public HTTPS API URL. In-app reminders remain available.";
    public static byte[] Decode(string? value)
    {
        try { var s = (value ?? "").Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '=')); }
        catch (FormatException) { return []; }
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Token() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static bool AllowedEndpoint(string endpoint, IConfiguration config)
    {
        var hosts = config.GetSection("Reminders:Push:AllowedHosts").Get<string[]>()
            ?? ["fcm.googleapis.com", "updates.push.services.mozilla.com", "web.push.apple.com"];
        return endpoint.Length <= 2048 && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Port == 443
            && uri.UserInfo == "" && uri.Fragment == "" && hosts.Contains(uri.DnsSafeHost, StringComparer.OrdinalIgnoreCase)
            && !IPAddress.TryParse(uri.Host, out _);
    }
    public async Task<PushResult> Send(BrowserSubscription subscription, string receipt, CancellationToken ct)
    {
        if (!Ready) return new("SetupRequired", SetupMessage);
        if (!AllowedEndpoint(subscription.Endpoint, config)) return new("Failed", "Push service host is not allowed.");
        try
        {
            var client = new WebPushClient(clients.CreateClient("ReminderPush"));
            var payload = JsonSerializer.Serialize(new { receipt, resolveUrl = config["Reminders:PublicApiBaseUrl"]!.TrimEnd('/') + "/api/reminders/push/resolve" });
            await client.SendNotificationAsync(new PushSubscription(subscription.Endpoint, subscription.P256dh, subscription.Auth), payload,
                new Dictionary<string, object> { ["vapidDetails"] = new VapidDetails(config["Reminders:Push:Subject"], PublicKey, config["Reminders:Push:PrivateKey"]), ["TTL"] = 300 }, ct);
            return new("Accepted", "Push service accepted; browser display not yet confirmed.");
        }
        catch (WebPushException e) when ((int)e.StatusCode is 404 or 410) { return new("Gone", "Browser subscription expired; enable push again."); }
        catch (WebPushException e) when ((int)e.StatusCode == 429) { return new("Retry", "Push service rate limited this rejected attempt."); }
        catch (WebPushException e) when ((int)e.StatusCode is >= 400 and < 500) { return new("Failed", "Push service rejected the request; check VAPID/subscription configuration."); }
        catch (Exception) { return new("Unknown", "Acceptance could not be determined. No automatic resend; awaiting browser acknowledgement."); }
    }
}
