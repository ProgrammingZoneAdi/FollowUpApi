using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Finance;

public sealed class PaymentProcessor(AppDbContext db, FinanceManager ledger, MerchantSettings settings, IRazorpayAdapter provider)
{
    private static string S(JsonElement e, string key) => e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    private static long N(JsonElement e, string key) => e.GetProperty(key).GetInt64();
    private static void Check(bool value, string message) => FinanceManager.Require(value, message);
    public async Task Receive(byte[] body, string signature, string eventId, CancellationToken ct)
    {
        Check(body.Length <= 262144 && eventId.Length is > 0 and <= 150, "Invalid webhook envelope.");
        using var doc = JsonDocument.Parse(body); var root = doc.RootElement;
        var m = settings.Resolve(S(root, "account_id"), body, signature);
        FinanceManager.Require(MerchantSettings.Verify(body, signature, m.WebhookSecret), "Invalid webhook signature.", 401);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await ledger.Lock(m.Tenant, ct);
        var hash = FinanceManager.Hash(Encoding.UTF8.GetString(body));
        var previous = await db.PaymentInbox.SingleOrDefaultAsync(x => x.Merchant == m.AccountId && x.Mode == m.Mode && x.EventId == eventId, ct);
        if (previous != null) { FinanceManager.Require(previous.CompanyId == m.Tenant && previous.Hash == hash, "Conflicting webhook event.", 409); return; }
        db.Add(new PaymentInbox { CompanyId = m.Tenant, Merchant = m.AccountId, Mode = m.Mode, EventId = eventId, Body = Encoding.UTF8.GetString(body), Hash = hash });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public static void ValidateLink(FeeLink link, JsonElement entity)
    {
        Check(S(entity,"reference_id") == link.Id.ToString("N") && N(entity,"amount") == link.AmountPaise && S(entity,"currency") == "INR", "Payment link amount/currency/reference mismatch.");
        Check(S(entity,"id").StartsWith("plink_"), "Provider link identity missing.");
        Check(S(entity,"order_id") == "" || S(entity,"order_id").StartsWith("order_"), "Invalid provider order identity.");
        Check(link.ProviderId == "" || link.ProviderId == S(entity,"id"), "Provider link identity mismatch.");
        Check(link.OrderId == "" || link.OrderId == S(entity,"order_id"), "Provider order identity mismatch.");
        var url = S(entity,"short_url");
        Check(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "rzp.io" && uri.UserInfo.Length == 0, "Unexpected payment URL.");
    }
    public async Task<bool> LinkOne(CancellationToken ct)
    {
        FeeLink? item; bool send; Guid lease;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var now = DateTime.UtcNow;
            item = (await db.FeeLinks.FromSqlInterpolated($"SELECT * FROM \"FeeLinks\" WHERE \"Attempts\" < 5 AND \"NextAttempt\" <= {now} AND (\"State\" IN ('Queued','Unknown','Ready','PartiallyPaid') OR (\"State\"='Dispatching' AND \"LeaseUntil\" < {now})) ORDER BY \"NextAttempt\" FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
            if (item == null) return false;
            send = item.State == "Queued"; lease = Guid.NewGuid(); item.Lease = lease; item.LeaseUntil = now.AddMinutes(2); item.State = "Dispatching"; item.Attempts++;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        try
        {
            var merchant = settings.Get(item.CompanyId, item.Mode, false); Check(merchant.AccountId == item.Merchant && merchant.Mode == item.Mode, "Merchant changed; reconcile with original account.");
            // Only a never-dispatched row can create. Timeout/crash always fetches by reference, never blindly POSTs again.
            var result = send ? await provider.Create(merchant, item, ct) : item.ProviderId.Length > 0 ? await provider.Get(merchant,"payment_links",item.ProviderId,ct) : await provider.Find(merchant,item.Id.ToString("N"),ct);
            if (result == null) throw new InvalidOperationException("Unknown creation outcome: provider reference not found; review required before new creation.");
            ValidateLink(item, result.Value);
            await using var tx = await db.Database.BeginTransactionAsync(ct); await ledger.Lock(item.CompanyId,ct); await db.Entry(item).ReloadAsync(ct);
            if(item.Lease != lease) return true;
            item.ProviderId=S(result.Value,"id"); if (S(result.Value,"order_id") != "") item.OrderId=S(result.Value,"order_id"); item.Url=S(result.Value,"short_url");
            item.State=S(result.Value,"status") switch { "paid"=>"Paid", "partially_paid"=>"PartiallyPaid", "cancelled"=>"Cancelled", "expired"=>"Expired", _=>"Ready" };
            item.Result="Provider link verified; collections require individual captured payments."; item.Lease=null; item.Attempts=0; item.NextAttempt=DateTime.UtcNow.AddMinutes(10);
            // Reconciliation polling also discovers missed callbacks. Inbox identity is separate from receipt identity.
            if(result.Value.TryGetProperty("payments",out var payments) && payments.ValueKind==JsonValueKind.Array)
                foreach(var payment in payments.EnumerateArray())
                {
                    var id=S(payment,"payment_id"); if(id.Length==0) id=S(payment,"id"); if(!id.StartsWith("pay_"))continue;
                    var eventId="poll:"+id;
                    if(!await db.PaymentInbox.AnyAsync(x=>x.Merchant==item.Merchant && x.Mode==item.Mode && x.EventId==eventId,ct))
                        db.Add(new PaymentInbox{CompanyId=item.CompanyId,Merchant=item.Merchant,Mode=item.Mode,EventId=eventId,Body=JsonSerializer.Serialize(new { @event="payment.captured", payload=new { payment=new { entity=new { id } }, payment_link=new { entity=new { id=item.ProviderId } } } }),Hash="internal authenticated provider poll"});
                }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        catch(Exception ex) when(ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear(); item=await db.FeeLinks.SingleAsync(x=>x.Id==item.Id,ct);
            if(item.Lease==lease){item.State="Unknown";item.Result="Outcome not confirmed. Safe reconciliation pending; no automatic re-create. "+ex.GetType().Name;item.Lease=null;item.NextAttempt=DateTime.UtcNow.AddMinutes(Math.Min(60,item.Attempts*5));await db.SaveChangesAsync(ct);}
        }
        db.ChangeTracker.Clear(); return true;
    }
    public async Task<bool> InboxOne(CancellationToken ct)
    {
        PaymentInbox? item; Guid lease;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            var now=DateTime.UtcNow;
            item=(await db.PaymentInbox.FromSqlInterpolated($"SELECT * FROM \"PaymentInbox\" WHERE \"Attempts\" < 6 AND \"NextAttempt\" <= {now} AND (\"State\"='Pending' OR (\"State\"='Leased' AND \"LeaseUntil\" < {now})) ORDER BY \"CreatedOn\" FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
            if(item==null)return false;
            lease=Guid.NewGuid();item.Lease=lease;item.LeaseUntil=now.AddMinutes(2);item.State="Leased";item.Attempts++;await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        try { await Reconcile(item,lease,ct); }
        catch(Exception ex) when(ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();item=await db.PaymentInbox.SingleAsync(x=>x.Id==item.Id,ct);
            if(item.Lease==lease){item.State=ex is WorkspaceException?"Rejected":item.Attempts>=6?"Review":"Pending";item.Result="Reconciliation not accepted: "+ex.GetType().Name;item.Lease=null;item.NextAttempt=DateTime.UtcNow.AddMinutes(item.Attempts*5);await db.SaveChangesAsync(ct);}
        }
        db.ChangeTracker.Clear();return true;
    }
    public async Task Reconcile(PaymentInbox item, Guid lease, CancellationToken ct)
    {
        var merchant=settings.Get(item.CompanyId, item.Mode, false); Check(merchant.AccountId==item.Merchant,"Wrong merchant.");
        using var doc=JsonDocument.Parse(item.Body);var root=doc.RootElement;var type=S(root,"event");
        if(type is not ("payment.captured" or "payment_link.paid" or "payment_link.partially_paid" or "refund.processed"))
        {item.State="Ignored";item.Result="Not a captured-payment or processed-refund event.";item.Lease=null;await db.SaveChangesAsync(ct);return;}
        var payload=root.GetProperty("payload");JsonElement? refund=null;
        var paymentId=type=="refund.processed"?S(payload.GetProperty("refund").GetProperty("entity"),"payment_id"):S(payload.GetProperty("payment").GetProperty("entity"),"id");
        if(type=="refund.processed") refund=await provider.Get(merchant,"refunds",S(payload.GetProperty("refund").GetProperty("entity"),"id"),ct);
        var payment=await provider.Get(merchant,"payments",paymentId,ct);
        Check(S(payment,"id")==paymentId && S(payment,"currency")=="INR","Wrong payment identity/currency.");
        Check(S(payment,"status") is "captured" or "refunded","Payment is not captured; no receipt may be posted.");
        var orderId=S(payment,"order_id");
        Check(orderId.StartsWith("order_"), "Captured payment order identity missing.");
        var callbackLinkId = payload.TryGetProperty("payment_link", out var linkHint) ? S(linkHint.GetProperty("entity"), "id") : "";
        var link=await db.FeeLinks.AsNoTracking().SingleOrDefaultAsync(x=>x.CompanyId==item.CompanyId && x.Merchant==item.Merchant && x.Mode==merchant.Mode
            && (x.OrderId==orderId || (x.OrderId=="" && callbackLinkId!="" && x.ProviderId==callbackLinkId)),ct)
            ?? throw new InvalidOperationException("Order not bound yet; retry after link reconciliation.");
        var linkEntity=await provider.Get(merchant,"payment_links",link.ProviderId,ct);ValidateLink(link,linkEntity);
        Check(S(linkEntity,"order_id") == orderId, "Authenticated link does not bind this payment order.");
        var order=await provider.Get(merchant,"orders",orderId,ct);
        Check(S(order,"id")==orderId && S(order,"currency")=="INR" && N(order,"amount")==link.AmountPaise,"Order amount/currency binding failed.");
        Check(N(payment,"amount")>0 && N(payment,"amount")<=link.AmountPaise,"Payment amount outside linked commitment.");
        if (payload.TryGetProperty("payment", out var callbackPayment))
        {
            var snapshot = callbackPayment.GetProperty("entity");
            if (snapshot.TryGetProperty("amount", out var amount)) Check(amount.GetInt64() == N(payment,"amount"), "Callback payment amount mismatch.");
            if (snapshot.TryGetProperty("currency", out _)) Check(S(snapshot,"currency") == "INR", "Callback currency mismatch.");
            if (snapshot.TryGetProperty("order_id", out _)) Check(S(snapshot,"order_id") == orderId, "Callback order mismatch.");
        }
        if(payload.TryGetProperty("payment_link",out var callbackLink))Check(S(callbackLink.GetProperty("entity"),"id")==link.ProviderId,"Callback link mismatch.");
        if(refund.HasValue) Check(S(refund.Value,"id")==S(payload.GetProperty("refund").GetProperty("entity"),"id") && S(refund.Value,"payment_id")==paymentId && S(refund.Value,"status")=="processed" && N(refund.Value,"amount")>0,"Refund is not processed or belongs to another payment.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);await ledger.Lock(item.CompanyId,ct);await db.Entry(item).ReloadAsync(ct);if(item.Lease!=lease)return;
        var persistedLink = await db.FeeLinks.SingleAsync(x => x.Id == link.Id && x.CompanyId == item.CompanyId, ct);
        Check(persistedLink.OrderId == "" || persistedLink.OrderId == orderId, "Concurrent order association conflict.");
        persistedLink.OrderId = orderId;
        var a=await db.FeeAccounts.SingleAsync(x=>x.CompanyId==item.CompanyId && x.Id==link.FeeAccountId,ct);
        var key="razorpay:"+merchant.Mode+":"+merchant.AccountId+":payment:"+paymentId;
        var receipt=await db.FeeEntries.SingleOrDefaultAsync(x=>x.CompanyId==item.CompanyId && x.UniqueKey==key,ct);
        if(receipt!=null)Check(receipt.FeeAccountId==a.Id && receipt.AmountPaise==N(payment,"amount"),"Existing receipt contradicts provider.");
        else
        {
            var already = await db.FeeEntries.Where(x => x.CompanyId == item.CompanyId && x.Kind == "Receipt" && x.ProviderOrderId == orderId && x.Mode == merchant.Mode && x.Merchant == merchant.AccountId).SumAsync(x => x.AmountPaise, ct);
            Check(already + N(payment,"amount") <= link.AmountPaise, "Captured payments exceed linked order amount.");
            receipt=new FeeEntry{CompanyId=item.CompanyId,FeeAccountId=a.Id,AmountPaise=N(payment,"amount"),Evidence="Razorpay " + merchant.Mode,Mode=merchant.Mode,Merchant=merchant.AccountId,Method=S(payment,"method"),Reference=paymentId,ProviderOrderId=orderId,Reason="Captured payment verified with merchant API",UniqueKey=key,OccurredAt=DateTimeOffset.FromUnixTimeSeconds(N(payment,"created_at")).UtcDateTime};
            db.Add(receipt);a.Version++;ledger.Audit(a,null,"Captured TEST payment INR "+(receipt.AmountPaise/100m).ToString("0.00"),"Razorpay verified test");
        }
        if(refund.HasValue)
        {
            var refundId=S(refund.Value,"id");var refundKey="razorpay:"+merchant.Mode+":"+merchant.AccountId+":refund:"+refundId;
            var old=await db.FeeEntries.SingleOrDefaultAsync(x=>x.CompanyId==item.CompanyId && x.UniqueKey==refundKey,ct);
            if(old!=null)Check(old.ReceiptId==receipt.Id && old.AmountPaise==N(refund.Value,"amount"),"Refund identity collision.");
            else
            {
                var returned=await db.FeeEntries.Where(x=>x.CompanyId==item.CompanyId && x.ReceiptId==receipt.Id && x.Kind=="Refund").SumAsync(x=>x.AmountPaise,ct);
                Check(returned+N(refund.Value,"amount")<=receipt.AmountPaise,"Refund exceeds receipt.");
                db.Add(new FeeEntry{CompanyId=item.CompanyId,FeeAccountId=a.Id,ReceiptId=receipt.Id,Kind="Refund",AmountPaise=N(refund.Value,"amount"),Evidence="Razorpay " + merchant.Mode,Mode=merchant.Mode,Merchant=merchant.AccountId,Method="Provider",Reference=refundId,UniqueKey=refundKey,Reason="Processed refund verified with merchant API",OccurredAt=DateTimeOffset.FromUnixTimeSeconds(N(refund.Value,"created_at")).UtcDateTime});
                a.Version++;ledger.Audit(a,null,"Processed TEST refund INR "+(N(refund.Value,"amount")/100m).ToString("0.00"),"Razorpay verified test");
            }
        }
        item.State="Processed";item.Result="Individual captured receipt/refund reconciled, not link face value.";item.Lease=null;
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
}

public sealed class PaymentWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<PaymentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!config.GetValue("Payments:WorkerEnabled",true))return;
        while(!stoppingToken.IsCancellationRequested)
        {
            try { using var scope=scopes.CreateScope();var p=scope.ServiceProvider.GetRequiredService<PaymentProcessor>();await p.LinkOne(stoppingToken);await p.InboxOne(stoppingToken); FollowUpApi.Common.WorkerPulse.Record("Payments", true); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex){FollowUpApi.Common.WorkerPulse.Record("Payments", false);logger.LogWarning("Payment worker unavailable ({ErrorType}); durable work retained.",ex.GetType().Name);}
            await Task.Delay(TimeSpan.FromSeconds(10),stoppingToken);
        }
    }
}
