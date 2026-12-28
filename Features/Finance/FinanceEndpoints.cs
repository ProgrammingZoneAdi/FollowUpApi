using System.Security.Claims;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Finance;

public static class FinanceEndpoints
{
    public static void MapFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        var g=app.MapGroup("/api/companies/{tenant:guid}/finance").RequireAuthorization().WithTags("Admission finance");
        g.AddEndpointFilter(async(ctx,next)=>{ctx.HttpContext.Response.Headers.CacheControl="no-store";return await next(ctx);});
        g.MapGet("/workspace",(Guid tenant,string? search,string? state,int? page,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.Workspace(tenant,Actor(u),search,state,page ?? 1,ct)));
        g.MapGet("/enquiries/{lead:guid}",(Guid tenant,Guid lead,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.View(tenant,Actor(u),lead,ct)));
        g.MapPost("/enquiries/{lead:guid}/plan",(Guid tenant,Guid lead,FeePlan r,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.Plan(tenant,Actor(u),lead,r,ct)));
        g.MapPost("/enquiries/{lead:guid}/manual",(Guid tenant,Guid lead,ManualFee r,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.Manual(tenant,Actor(u),lead,r,ct)));
        g.MapPost("/enquiries/{lead:guid}/links",(Guid tenant,Guid lead,LinkRequest r,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.Link(tenant,Actor(u),lead,r,ct)));
        g.MapPost("/enquiries/{lead:guid}/reminder",(Guid tenant,Guid lead,FeePlan r,ClaimsPrincipal u,FinanceManager m,CancellationToken ct)=>Run(()=>m.Reminder(tenant,Actor(u),lead,r.Version,ct)));
        g.MapGet("/health",(Guid tenant,ClaimsPrincipal u,AppDbContext db,ICompanyAccessService access,MerchantSettings settings,CancellationToken ct)=>Run(async()=>{
            FinanceManager.Require(await access.HasCapabilityAsync(tenant,Actor(u),"integrations.manage",ct),"Owner access required.",403);
            var ready=false;var setup="Configure server-side Payments:Merchants:<companyId>: AccountId, KeyId, KeySecret, WebhookSecret and Mode=test.";
            try{var merchant=settings.Get(tenant);ready=true;setup=merchant.Mode + " credentials configured; live activation requires operator evidence gates. Delivery is verified only per reconciled event.";}catch(WorkspaceException ex){setup=ex.Message;}
            return new {ready,setup,webhook="/api/payments/razorpay/webhook",events=await db.PaymentInbox.Where(x=>x.CompanyId==tenant).OrderByDescending(x=>x.CreatedOn).Take(100).Select(x=>new{x.Id,x.State,x.Result,x.Attempts,x.CreatedOn}).ToListAsync(ct)};
        }));
        g.MapPost("/events/{id:guid}/retry",(Guid tenant,Guid id,ClaimsPrincipal u,AppDbContext db,ICompanyAccessService access,FinanceManager m,CancellationToken ct)=>Run(async()=>{
            FinanceManager.Require(await access.HasCapabilityAsync(tenant,Actor(u),"integrations.manage",ct),"Owner access required.",403);
            await using var tx=await db.Database.BeginTransactionAsync(ct);await m.Lock(tenant,ct);
            var row=(await db.PaymentInbox.FromSqlInterpolated($"SELECT * FROM \"PaymentInbox\" WHERE \"CompanyId\"={tenant} AND \"Id\"={id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault()??throw new WorkspaceException(404,"Event not found.");
            FinanceManager.Require(row.State is "Review" or "Rejected","Only failed review events can retry.",409);
            row.State="Pending";row.Attempts=0;row.NextAttempt=DateTime.UtcNow;row.UpdatedBy=Actor(u);row.UpdatedOn=DateTime.UtcNow;
            db.EducationEvents.Add(new DataContext.Entities.EducationEvent { CompanyId=tenant,EntityId=id,Kind="Finance",CreatedBy=Actor(u),RequestKey=Guid.NewGuid(),Description="Owner requested payment-event reconciliation retry; no collection asserted." });
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return new{row.State};
        }));
        g.MapPost("/links/{id:guid}/reconcile",(Guid tenant,Guid id,ClaimsPrincipal u,AppDbContext db,ICompanyAccessService access,FinanceManager m,CancellationToken ct)=>Run(async()=>{
            FinanceManager.Require(await access.HasCapabilityAsync(tenant,Actor(u),"integrations.manage",ct),"Owner access required.",403);
            await using var tx=await db.Database.BeginTransactionAsync(ct);await m.Lock(tenant,ct);
            var row=(await db.FeeLinks.FromSqlInterpolated($"SELECT * FROM \"FeeLinks\" WHERE \"CompanyId\"={tenant} AND \"Id\"={id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault()??throw new WorkspaceException(404,"Link not found.");
            FinanceManager.Require(row.State!="Queued" && (row.Lease==null || row.LeaseUntil<DateTime.UtcNow),"A request is currently processing.",409);
            row.State="Unknown";row.Attempts=0;row.NextAttempt=DateTime.UtcNow;row.Lease=null;
            var fee=await db.FeeAccounts.SingleAsync(x=>x.CompanyId==tenant && x.Id==row.FeeAccountId,ct);m.Audit(fee,Actor(u),"Link reconciliation requested; creation will not be resent.","Owner action");
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return new{row.State};
        }));
        app.MapPost("/api/payments/razorpay/webhook",async(HttpRequest request,PaymentProcessor p,CancellationToken ct)=>{
            try{
                using var memory=new MemoryStream();var buffer=new byte[8192];int count;
                while((count=await request.Body.ReadAsync(buffer,ct))>0){if(memory.Length+count>262144)return Results.StatusCode(413);await memory.WriteAsync(buffer.AsMemory(0,count),ct);}
                await p.Receive(memory.ToArray(),request.Headers["X-Razorpay-Signature"].ToString(),request.Headers["X-Razorpay-Event-Id"].ToString(),ct);
                return Results.Ok(new{received=true});
            }catch(WorkspaceException ex){return Results.Json(ApiResponse<object>.Fail(ex.Message),statusCode:ex.Status);}
            catch(JsonException){return Results.BadRequest();}
        }).AllowAnonymous();
    }
    private static Guid Actor(ClaimsPrincipal u)=>Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try{return Results.Ok(ApiResponse<object>.Ok(await action()));}
        catch(WorkspaceException ex){return Results.Json(ApiResponse<object>.Fail(ex.Message),statusCode:ex.Status);}
        catch(Exception ex)when(ex is DbUpdateException || DatabaseConflict.IsConcurrentWrite(ex)){return Results.Json(ApiResponse<object>.Fail("Finance changed. Refresh or retry the same request reference."),statusCode:409);}
    }
}
