using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext.Entities;
using Microsoft.AspNetCore.DataProtection;

namespace FollowUpApi.Features.WhatsApp;

public sealed record CloudCredentials(string Token, string AppSecret, string VerifyToken);
public sealed class CloudSecrets(IDataProtectionProvider provider)
{
    private IDataProtector Protector(Guid tenant) => provider.CreateProtector("FollowUp.WhatsApp.v1", tenant.ToString());
    public string Protect(Guid tenant, CloudCredentials value) => Protector(tenant).Protect(JsonSerializer.Serialize(value));
    public CloudCredentials Read(WhatsAppAccount account) => JsonSerializer.Deserialize<CloudCredentials>(Protector(account.CompanyId).Unprotect(account.ProtectedCredentials))!;
    public static bool Verify(byte[] bytes, string signature, string secret)
    {
        try { return signature.StartsWith("sha256=", StringComparison.Ordinal) && CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), bytes), Convert.FromHexString(signature[7..])); }
        catch (FormatException) { return false; }
    }
}

public interface IWhatsAppCloud
{
    Task<string> Send(WhatsAppAccount account, string recipient, WhatsAppMessage message, CancellationToken ct);
    Task<string> Sync(WhatsAppAccount account, CancellationToken ct);
}

public sealed class WhatsAppCloud(IHttpClientFactory clients, CloudSecrets secrets) : IWhatsAppCloud
{
    private async Task<JsonElement> Request(WhatsAppAccount account, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "https://graph.facebook.com/" + account.GraphVersion + "/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.Read(account).Token);
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await clients.CreateClient("WhatsAppCloud").SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Meta request not confirmed (HTTP " + (int)response.StatusCode + "). Check connection and account permissions.", null, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
    public async Task<string> Send(WhatsAppAccount a, string recipient, WhatsAppMessage m, CancellationToken ct)
    {
        // opaque callback identity reconciles acceptance even if the POST response is lost.
        var payload = new Dictionary<string, object> { ["messaging_product"] = "whatsapp", ["recipient_type"] = "individual", ["to"] = recipient,
            ["biz_opaque_callback_data"] = m.Id.ToString("N"), ["type"] = m.Kind == "Template" ? "template" : "text" };
        if (m.Kind == "Template") payload["template"] = new { name = m.Template, language = new { code = m.Language }, components = JsonSerializer.Deserialize<JsonElement>(m.ComponentsJson) };
        else payload["text"] = new { body = m.Body, preview_url = false };
        var result = await Request(a, HttpMethod.Post, a.PhoneId + "/messages", payload, ct);
        return result.GetProperty("messages")[0].GetProperty("id").GetString() ?? throw new InvalidOperationException("Missing message identity");
    }
    public async Task<string> Sync(WhatsAppAccount a, CancellationToken ct)
    {
        // Check that the configured phone belongs to this WABA, rather than trusting a pasted phone ID.
        var phones = await Request(a, HttpMethod.Get, a.WabaId + "/phone_numbers?fields=id&limit=100", null, ct);
        if (!phones.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetString() == a.PhoneId))
            throw new InvalidOperationException("Phone number is not in the configured WhatsApp account (first 100 numbers). Check account binding.");
        var rows = new List<JsonElement>(); string? after = null;
        for (var page = 0; page < 20; page++)
        {
            var response = await Request(a, HttpMethod.Get, a.WabaId + "/message_templates?fields=id,name,language,status,category,components&limit=100" + (after == null ? "" : "&after=" + Uri.EscapeDataString(after)), null, ct);
            rows.AddRange(response.GetProperty("data").EnumerateArray().Select(x => x.Clone()));
            if (!response.TryGetProperty("paging", out var paging) || !paging.TryGetProperty("next", out _)) return JsonSerializer.Serialize(rows);
            after = paging.GetProperty("cursors").GetProperty("after").GetString();
        }
        throw new InvalidOperationException("Template sync exceeds 2000 records; narrow the provider account before enabling sends.");
    }
}
