using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.WhatsApp;

public sealed class WhatsAppProcessor(AppDbContext db, WhatsAppManager manager, CloudSecrets secrets, IWhatsAppCloud cloud)
{
    private static string S(JsonElement e, string name) => e.TryGetProperty(name, out var p) ? p.GetString() ?? "" : "";
    private static DateTime Time(JsonElement e) => long.TryParse(S(e, "timestamp"), out var seconds) && seconds is > 0 and < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime : throw new WorkspaceException(400, "Invalid event timestamp.");
    public async Task Receive(byte[] body, string signature, CancellationToken ct)
    {
        WhatsAppManager.Require(body.Length <= 262144, "Webhook body too large.", 413);
        using var json = JsonDocument.Parse(body);
        WhatsAppManager.Require(S(json.RootElement, "object") == "whatsapp_business_account", "Invalid webhook object.");
        // Validate every account binding and signature before writing anything in a mixed envelope.
        var events = new List<(WhatsAppAccount Account, JsonElement Value)>();
        foreach (var entry in json.RootElement.GetProperty("entry").EnumerateArray())
        foreach (var change in entry.GetProperty("changes").EnumerateArray())
        {
            if (S(change, "field") != "messages") continue;
            var value = change.GetProperty("value"); var phone = S(value.GetProperty("metadata"), "phone_number_id");
            var a = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.PhoneId == phone && x.WabaId == S(entry, "id"), ct);
            WhatsAppManager.Require(a != null && CloudSecrets.Verify(body, signature, secrets.Read(a).AppSecret), "Invalid account or webhook signature.", 401);
            events.Add((a!, value.Clone()));
        }
        WhatsAppManager.Require(events.Count > 0, "No supported account-bound events.");
        // One tenant per envelope avoids inconsistent multi-tenant lock ordering.
        WhatsAppManager.Require(events.Select(x => x.Account.CompanyId).Distinct().Count() == 1, "Mixed-account envelopes are not supported.");
        var tenant = events[0].Account.CompanyId;
        await using var tx = await db.Database.BeginTransactionAsync(ct); await manager.Lock(tenant, ct);
        foreach (var (_, value) in events)
        {
            if (value.TryGetProperty("messages", out var messages)) foreach (var e in messages.EnumerateArray())
            {
                var providerId = S(e, "id"); WhatsAppManager.Require(providerId.Length is > 0 and <= 300, "Invalid message identity.");
                if (db.WhatsAppMessages.Local.Any(x => x.CompanyId == tenant && x.ProviderId == providerId) || await db.WhatsAppMessages.AnyAsync(x => x.CompanyId == tenant && x.ProviderId == providerId, ct)) continue;
                var recipient = WhatsAppManager.Phone(S(e, "from"));
                var c = db.WhatsAppConversations.Local.FirstOrDefault(x => x.CompanyId == tenant && x.Recipient == recipient)
                    ?? await db.WhatsAppConversations.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Recipient == recipient, ct);
                if (c == null) { c = new() { CompanyId = tenant, Recipient = recipient }; db.Add(c); }
                var time = Time(e); WhatsAppManager.Require(time <= DateTime.UtcNow.AddMinutes(5), "Future inbound timestamp rejected.");
                if (c.LastInboundAt == null || time > c.LastInboundAt) c.LastInboundAt = time; c.Version++;
                var text = S(e, "type") == "text" ? S(e.GetProperty("text"), "body") : "[Attachment or non-text message received; media access is restricted to triage and not implemented.]";
                WhatsAppManager.Require(text.Length <= 10000, "Message too long.");
                db.Add(new WhatsAppMessage { CompanyId = tenant, ConversationId = c.Id, ProviderId = providerId, Body = text, Kind = S(e, "type") == "text" ? "Text" : "Attachment", OccurredAt = time });
                if (new[] { "STOP", "UNSUBSCRIBE", "CANCEL", "STOP ALL" }.Contains(text.Trim().ToUpperInvariant()))
                {
                    c.BroadOptOut = true;
                    db.Add(new WhatsAppConsent { CompanyId = tenant, ConversationId = c.Id, Purpose = "All", Granted = false, Source = "Verified inbound opt-out " + providerId, EvidenceAt = time });
                    foreach (var m in await db.WhatsAppMessages.Where(x => x.CompanyId == tenant && x.ConversationId == c.Id && (x.State == "Queued" || x.State == "Waiting")).ToListAsync(ct)) { m.State = "Suppressed"; m.Result = "Verified recipient opt-out."; m.Version++; }
                }
            }
            if (value.TryGetProperty("statuses", out var statuses)) foreach (var status in statuses.EnumerateArray())
            {
                var key = "status:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(S(status, "id") + ":" + S(status, "status") + ":" + S(status, "timestamp"))));
                if (db.WhatsAppEvents.Local.Any(x => x.CompanyId == tenant && x.EventKey == key) || await db.WhatsAppEvents.AnyAsync(x => x.CompanyId == tenant && x.EventKey == key, ct)) continue;
                var ev = new WhatsAppEvent { CompanyId = tenant, EventKey = key, Kind = "Pending callback", Detail = status.GetRawText() }; db.Add(ev);
                await Apply(ev, ct);
            }
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    private async Task Apply(WhatsAppEvent ev, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(ev.Detail); var s = doc.RootElement;
        var providerId = S(s, "id"); var opaque = S(s, "biz_opaque_callback_data"); Guid.TryParse(opaque, out var correlation);
        var m = await db.WhatsAppMessages.SingleOrDefaultAsync(x => x.CompanyId == ev.CompanyId && x.Direction == "Outgoing" && ((providerId != "" && x.ProviderId == providerId) || (correlation != Guid.Empty && x.Id == correlation)), ct);
        if (m == null) return; // Retain callback; worker retries matching after the send response is committed.
        var c = await db.WhatsAppConversations.SingleAsync(x => x.CompanyId == ev.CompanyId && x.Id == m.ConversationId, ct);
        WhatsAppManager.Require(S(s, "recipient_id") == c.Recipient && providerId.Length > 0 && (m.ProviderId == "" || m.ProviderId == providerId), "Callback recipient/message binding mismatch.", 400);
        var state = S(s, "status") switch { "sent" => "Sent", "delivered" => "Delivered", "read" => "Read", "failed" => "Failed", _ => "" };
        if (state == "") { ev.Kind = "Ignored callback"; return; }
        m.ProviderId = providerId;
        static int Rank(string state) => state switch { "Read" => 5, "Delivered" => 4, "Failed" => 3, "Sent" => 2, "Accepted" => 1, _ => 0 };
        if (Rank(state) > Rank(m.State)) m.State = state;
        m.Result = "Verified Meta status: " + m.State + "."; m.Version++; m.Lease = null;
        ev.ConversationId = c.Id; ev.Kind = "Callback";
    }
    public async Task Work(CancellationToken ct)
    {
        await new WhatsAppFreshness(db, cloud).RefreshOne(ct);
        await db.WhatsAppEvents.Where(x => x.Kind == "Pending callback" && x.CreatedOn < DateTime.UtcNow.AddDays(-7))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Kind, "Unmatched callback review"), ct);
        // Expired dispatch means outcome unknown; never issue another POST automatically.
        await db.WhatsAppMessages.Where(x => x.State == "Dispatching" && x.LeaseUntil < DateTime.UtcNow)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Unknown").SetProperty(x => x.Result, "Provider outcome unknown. Await a verified callback; do not resend blindly."), ct);
        var pending = await db.WhatsAppEvents.AsNoTracking().Where(x => x.Kind == "Pending callback").OrderBy(x => x.CreatedOn).Take(20).ToListAsync(ct);
        foreach (var e in pending)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct); await manager.Lock(e.CompanyId, ct);
            var row = await db.WhatsAppEvents.SingleAsync(x => x.Id == e.Id, ct); await Apply(row, ct); await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); db.ChangeTracker.Clear();
        }
        var candidate = await db.WhatsAppMessages.AsNoTracking().Where(x => (x.State == "Queued" || x.State == "Waiting") && (x.NotBefore == null || x.NotBefore <= DateTime.UtcNow)).OrderBy(x => x.CreatedOn).FirstOrDefaultAsync(ct);
        if (candidate == null) return;
        WhatsAppAccount account; WhatsAppConversation conversation; WhatsAppMessage message;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await manager.Lock(candidate.CompanyId, ct);
            message = await db.WhatsAppMessages.SingleAsync(x => x.Id == candidate.Id, ct); if (message.State is not ("Queued" or "Waiting")) return;
            conversation = await db.WhatsAppConversations.SingleAsync(x => x.Id == message.ConversationId && x.CompanyId == message.CompanyId, ct);
            account = await db.WhatsAppAccounts.SingleAsync(x => x.CompanyId == message.CompanyId, ct);
            if (!await new Features.Automations.AutomationManager(db, manager).BeforeSend(message, ct))
            {
                await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return;
            }
            try
            {
                var role = await manager.Role(message.CompanyId, message.CreatedBy ?? Guid.Empty, ct);
                await manager.CheckLead(message.CompanyId, message.CreatedBy ?? Guid.Empty, conversation, message.LeadId, WhatsAppManager.Manager(role), ct);
                WhatsAppManager.Require(WhatsAppManager.Manager(role) || conversation.OwnerId == message.CreatedBy, "Conversation ownership changed.", 403);
                await manager.Eligible(account, conversation, message, ct);
            }
            catch (WorkspaceException ex)
            {
                message.State = ex.Status == 503 ? "Waiting" : "Suppressed"; message.NotBefore = ex.Status == 503 ? DateTime.UtcNow.AddMinutes(5) : message.NotBefore;
                message.Result = ex.Message; message.Version++; await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return;
            }
            message.State = "Dispatching"; message.Lease = Guid.NewGuid(); message.LeaseUntil = DateTime.UtcNow.AddMinutes(2); message.Version++;
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        }
        var lease = message.Lease; string providerId = ""; string result;
        try { providerId = await cloud.Send(account, conversation.Recipient, message, ct); result = "Accepted by Meta; not proof of delivery."; }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { result = "Outcome unknown. Await verified callback; no automatic resend. Check provider connection."; }
        db.ChangeTracker.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await manager.Lock(message.CompanyId, ct); var current = await db.WhatsAppMessages.SingleAsync(x => x.Id == message.Id, ct);
            if (current.Lease == lease && current.State == "Dispatching")
            {
                current.ProviderId = providerId; current.State = providerId == "" ? "Unknown" : "Accepted"; current.Result = result; current.Lease = null; current.Version++;
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
    }
}

public sealed class WhatsAppWorker(IServiceScopeFactory factory, ILogger<WhatsAppWorker> logger, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("WhatsApp:WorkerEnabled", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { using var scope = factory.CreateScope(); await scope.ServiceProvider.GetRequiredService<WhatsAppProcessor>().Work(stoppingToken); FollowUpApi.Common.WorkerPulse.Record("WhatsApp", true); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { FollowUpApi.Common.WorkerPulse.Record("WhatsApp", false); logger.LogWarning("WhatsApp worker needs attention ({Type}); durable work retained", ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
