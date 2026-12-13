using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Workspace;

namespace FollowUpApi.Features.Finance;

public sealed record Merchant(Guid Tenant, string AccountId, string KeyId, string Secret, string WebhookSecret, string Mode);
public sealed class MerchantSettings(IConfiguration config)
{
    public Merchant Get(Guid tenant)
    {
        var s = config.GetSection("Payments:Merchants:" + tenant);
        var m = new Merchant(tenant, s["AccountId"] ?? "", s["KeyId"] ?? "", s["KeySecret"] ?? "", s["WebhookSecret"] ?? "", s["Mode"] ?? "test");
        if (m.Mode != "test" || !m.KeyId.StartsWith("rzp_test_") || !m.AccountId.StartsWith("acc_") || m.Secret.Length < 8 || m.WebhookSecret.Length < 16)
            throw new WorkspaceException(409, "Razorpay test merchant setup required. Live mode is gated until sandbox verification.");
        if (config.GetSection("Payments:Merchants").GetChildren().Count(x => x["AccountId"] == m.AccountId) != 1)
            throw new WorkspaceException(409, "Merchant account must belong to exactly one institute.");
        return m;
    }
    public Merchant Resolve(string account)
    {
        var matches = config.GetSection("Payments:Merchants").GetChildren().Where(x => x["AccountId"] == account).ToArray();
        if (matches.Length != 1 || !Guid.TryParse(matches[0].Key, out var tenant)) throw new WorkspaceException(401, "Unknown merchant.");
        return Get(tenant);
    }
    public static bool Verify(byte[] body, string signature, string secret)
    {
        try { return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body), Convert.FromHexString(signature)); }
        catch (FormatException) { return false; }
    }
}

public interface IRazorpayAdapter
{
    Task<JsonElement> Create(Merchant merchant, FeeLink link, CancellationToken ct);
    Task<JsonElement?> Find(Merchant merchant, string reference, CancellationToken ct);
    Task<JsonElement> Get(Merchant merchant, string kind, string id, CancellationToken ct);
}

public sealed class RazorpayAdapter(IHttpClientFactory factory) : IRazorpayAdapter
{
    private async Task<JsonElement> Send(Merchant m, HttpMethod method, string path, object? value, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "https://api.razorpay.com/v1/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(m.KeyId + ":" + m.Secret)));
        if (value != null) request.Content = JsonContent.Create(value);
        using var response = await factory.CreateClient("Razorpay").SendAsync(request, ct);
        // Never include provider response/customer data or credentials in error logs.
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Razorpay request not confirmed: HTTP " + (int)response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
    public Task<JsonElement> Create(Merchant m, FeeLink link, CancellationToken ct) => Send(m, HttpMethod.Post, "payment_links", new {
        amount = link.AmountPaise, currency = "INR", accept_partial = true, reference_id = link.Id.ToString("N"),
        description = "Institute admission fee — test mode", notify = new { sms = false, email = false }, reminder_enable = false,
        notes = new { fee_account = link.FeeAccountId.ToString(), tenant = link.CompanyId.ToString() }
    }, ct);
    public async Task<JsonElement?> Find(Merchant m, string reference, CancellationToken ct)
    {
        var result = await Send(m, HttpMethod.Get, "payment_links?reference_id=" + Uri.EscapeDataString(reference), null, ct);
        var rows = result.GetProperty("payment_links").EnumerateArray().Where(x => x.GetProperty("reference_id").GetString() == reference).ToArray();
        if (rows.Length > 1) throw new InvalidOperationException("Ambiguous provider reference; manual reconciliation required.");
        return rows.Length == 1 ? rows[0].Clone() : null;
    }
    public Task<JsonElement> Get(Merchant m, string kind, string id, CancellationToken ct)
    {
        if (kind is not ("payment_links" or "payments" or "refunds" or "orders") || id.Length > 100 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new WorkspaceException(400, "Invalid provider identifier.");
        return Send(m, HttpMethod.Get, kind + "/" + id, null, ct);
    }
}
