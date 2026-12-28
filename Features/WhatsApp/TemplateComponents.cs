using System.Text.Json;
using System.Text.RegularExpressions;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Workspace;

namespace FollowUpApi.Features.WhatsApp;

public sealed record TemplateBinding(string[] Body, string Url, string Document);
public sealed record RenderedTemplate(string Body, string ComponentsJson);
public static class TemplateComponents
{
    public static readonly string[] Fields = ["Student", "Course", "DemoTime", "DemoLocation", "Amount", "PaymentUrl", "BrochureUrl"];
    private static void Require(bool condition, string message) { if (!condition) throw new WorkspaceException(409, message); }
    public static JsonElement Definition(WhatsAppAccount a, string name, string language, string purpose)
    {
        using var doc = JsonDocument.Parse(a.TemplatesJson);
        var matches = doc.RootElement.EnumerateArray().Where(t => t.GetProperty("name").GetString() == name && t.GetProperty("language").GetString() == language && t.GetProperty("status").GetString() == "APPROVED" && string.Equals(t.GetProperty("category").GetString(), purpose, StringComparison.OrdinalIgnoreCase)).ToArray();
        Require(matches.Length == 1, "Select a currently approved template with matching language and purpose.");
        return matches[0].Clone();
    }
    public static bool PublicHttps(string value) => Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme == "https" && !u.IsLoopback && u.UserInfo == "" && u.Host.Contains('.') && !u.Host.EndsWith(".invalid") && !u.Host.EndsWith(".local") && !System.Net.IPAddress.TryParse(u.Host, out _);
    public static RenderedTemplate Render(JsonElement template, TemplateBinding binding, IReadOnlyDictionary<string, string> values)
    {
        string Value(string key) { Require(Fields.Contains(key) && values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), "Missing approved template value: " + key); return values[key]; }
        Require(binding.Body.Length <= 20 && binding.Body.All(Fields.Contains), "Choose known template body fields (maximum 20).");
        var result = new List<object>(); var rendered = new List<string>(); var bodyFound = false; var urlFound = false; var documentFound = false;
        foreach (var c in template.GetProperty("components").EnumerateArray())
        {
            var type = c.GetProperty("type").GetString();
            if (type == "BODY")
            {
                bodyFound = true; var text = c.GetProperty("text").GetString()!;
                var placeholders = Regex.Matches(text, @"\{\{([^{}]+)\}\}").Select(x => x.Groups[1].Value).Distinct().ToArray();
                Require(placeholders.SequenceEqual(Enumerable.Range(1, placeholders.Length).Select(x => x.ToString())) && placeholders.Length == binding.Body.Length, "Body mappings must match approved positional parameters in order. Named parameters require a separately reviewed mapping.");
                var parameters = binding.Body.Select(key => new { type = "text", text = Value(key) }).ToArray();
                if (parameters.Length > 0) result.Add(new { type = "body", parameters });
                rendered.Add(Regex.Replace(text, @"\{\{(\d+)\}\}", m => parameters[int.Parse(m.Groups[1].Value) - 1].text));
            }
            else if (type == "HEADER" && c.TryGetProperty("format", out var format) && format.GetString() == "DOCUMENT")
            {
                documentFound = true; Require(binding.Document == "BrochureUrl", "An approved course brochure is required for the document header."); var link = Value(binding.Document);
                Require(PublicHttps(link), "Brochure requires a public HTTPS URL.");
                result.Add(new { type = "header", parameters = new[] { new { type = "document", document = new { link } } } }); rendered.Add("Brochure: " + link);
            }
            else if (type is "HEADER" or "FOOTER")
            {
                Require(c.TryGetProperty("text", out var text) && !text.GetString()!.Contains("{{"), "Only static text headers/footers and approved document headers are supported."); rendered.Add(text.GetString()!);
            }
            else if (type == "BUTTONS")
            {
                var buttons = c.GetProperty("buttons").EnumerateArray().ToArray(); Require(buttons.Length == 1 && buttons[0].GetProperty("type").GetString() == "URL", "Select a template with at most one approved URL button.");
                var url = buttons[0].GetProperty("url").GetString()!; Require(PublicHttps(url.Replace("{{1}}", "sample")), "Approved button must use public HTTPS.");
                if (url.Contains("{{"))
                {
                    urlFound = true; Require(url.EndsWith("{{1}}") && !url[..^5].Contains("{{") && binding.Url is "PaymentUrl" or "BrochureUrl", "URL button needs an approved payment or brochure binding.");
                    var full = Value(binding.Url); var prefix = url[..^5]; Require(PublicHttps(full) && full.StartsWith(prefix, StringComparison.Ordinal) && full.Length > prefix.Length, "Bound URL does not match the approved template prefix.");
                    result.Add(new { type = "button", sub_type = "url", index = "0", parameters = new[] { new { type = "text", text = full[prefix.Length..] } } }); rendered.Add("Open: " + full);
                }
                else { Require(binding.Url == "", "Static URL button cannot accept a dynamic binding."); rendered.Add("Open: " + url); }
            }
            else throw new WorkspaceException(409, "Unsupported template component: " + type);
        }
        Require(bodyFound && (urlFound || binding.Url == "") && (documentFound || binding.Document == ""), "Template component mappings do not match the approved template.");
        return new(string.Join("\n", rendered), JsonSerializer.Serialize(result));
    }
    public static bool Approved(WhatsAppAccount a, WhatsAppMessage m)
    {
        try
        {
            var t = Definition(a, m.Template, m.Language, m.Purpose);
            // Dynamic outbound content can only originate in the server domain binder, never a client payload.
            if (m.AutomationRunId != null) return true;
            Render(t, new([], "", ""), new Dictionary<string, string>()); return m.ComponentsJson == "[]";
        }
        catch (Exception ex) when (ex is WorkspaceException or JsonException or InvalidOperationException) { return false; }
    }
}
