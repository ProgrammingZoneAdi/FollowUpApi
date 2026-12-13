using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.WhatsApp;

public static class WhatsAppEndpoints
{
    private static Guid Actor(ClaimsPrincipal p) => Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try { return Results.Ok(await action()); }
        catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); }
        catch (DbUpdateException) { return Results.Conflict(new { message = "Record changed or identity is already bound. Refresh and review before retrying." }); }
        catch (HttpRequestException) { return Results.Json(new { message = "Meta connection could not be verified. Check account credentials, permissions and connectivity, then retry sync." }, statusCode: 502); }
        catch (InvalidOperationException) { return Results.Json(new { message = "Meta account binding or response could not be verified. Check WABA/phone IDs, permissions and template configuration before retrying." }, statusCode: 502); }
        catch (CryptographicException) { return Results.Json(new { message = "Credential decryption unavailable. Restore the server Data Protection key ring." }, statusCode: 503); }
    }
    public static void MapWhatsAppEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{tenant:guid}/whatsapp").RequireAuthorization().WithTags("Official WhatsApp");
        g.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(ctx); });
        g.MapGet("/health", (Guid tenant, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Health(tenant, Actor(u), ct)));
        g.MapGet("/members", (Guid tenant, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Members(tenant, Actor(u), ct)));
        g.MapPost("/setup", (Guid tenant, AccountSetup r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Setup(tenant, Actor(u), r, ct)));
        g.MapPost("/sync", (Guid tenant, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Sync(tenant, Actor(u), ct)));
        g.MapGet("/conversations", (Guid tenant, int? page, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.List(tenant, Actor(u), page ?? 1, ct)));
        g.MapPost("/conversations", (Guid tenant, OpenConversation r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Open(tenant, Actor(u), r.Recipient, ct)));
        g.MapGet("/conversations/{id:guid}", (Guid tenant, Guid id, int? page, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Thread(tenant, Actor(u), id, page ?? 1, ct)));
        g.MapPost("/conversations/{id:guid}/handoff", (Guid tenant, Guid id, ConversationChange r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Change(tenant, Actor(u), id, r, ct)));
        g.MapPost("/conversations/{id:guid}/consent", (Guid tenant, Guid id, ConsentChange r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Consent(tenant, Actor(u), id, r, ct)));
        g.MapPost("/conversations/{id:guid}/messages", (Guid tenant, Guid id, MessageDraft r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Queue(tenant, Actor(u), id, r, ct)));
        g.MapPost("/messages/{id:guid}/context", (Guid tenant, Guid id, MessageShare r, ClaimsPrincipal u, WhatsAppManager m, CancellationToken ct) => Run(() => m.Share(tenant, Actor(u), id, r, ct)));
        // Account ID is only a lookup hint. Shared-secret verification is mandatory.
        app.MapGet("/api/whatsapp/webhook/{account:guid}", async (Guid account, HttpRequest r, AppDbContext db, CloudSecrets secrets, CancellationToken ct) =>
        {
            var a = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == account, ct);
            if (a == null || r.Query["hub.mode"] != "subscribe") return Results.Unauthorized();
            var expected = SHA256.HashData(Encoding.UTF8.GetBytes(secrets.Read(a).VerifyToken));
            var actual = SHA256.HashData(Encoding.UTF8.GetBytes(r.Query["hub.verify_token"].ToString()));
            return CryptographicOperations.FixedTimeEquals(expected, actual) ? Results.Text(r.Query["hub.challenge"].ToString()) : Results.Unauthorized();
        });
        app.MapPost("/api/whatsapp/webhook/{account:guid}", async (Guid account, HttpRequest request, AppDbContext db, WhatsAppProcessor processor, CancellationToken ct) =>
        {
            try
            {
                using var stream = new MemoryStream(); var buffer = new byte[8192]; int read;
                while ((read = await request.Body.ReadAsync(buffer, ct)) > 0) { if (stream.Length + read > 262144) return Results.StatusCode(413); await stream.WriteAsync(buffer.AsMemory(0, read), ct); }
                var bytes = stream.ToArray(); using var doc = JsonDocument.Parse(bytes);
                var a = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == account, ct);
                if (a == null || doc.RootElement.GetProperty("entry").EnumerateArray().Any(e => e.GetProperty("id").GetString() != a.WabaId)) return Results.Unauthorized();
                await processor.Receive(bytes, request.Headers["X-Hub-Signature-256"].ToString(), ct); return Results.Ok(new { received = true });
            }
            catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return Results.BadRequest(new { message = "Invalid WhatsApp event envelope." }); }
        });
    }
    public sealed record OpenConversation(string Recipient);
}
