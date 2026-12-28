using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Authentication;
using FollowUpApi.Features.CompanyManagement;
using FollowUpApi.Features.CompanyUsers;
using FollowUpApi.Features.Courses;
using FollowUpApi.Features.Dashboard;
using FollowUpApi.Features.FollowUps;
using FollowUpApi.Features.Leads;
using FollowUpApi.Features.LeadSources;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using FollowUpApi.Features.Reminders;
using FollowUpApi.Features.Capture;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Automations;
using FollowUpApi.Features.Reporting;
using FollowUpApi.Features.Institute;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
RuntimeConfiguration.Validate(builder.Configuration, builder.Environment.IsDevelopment());
// A single structured sink avoids requiring machine-level Windows EventLog access.
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
if (!builder.Environment.IsDevelopment())
    builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var address in builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(IPAddress.Parse(address));
});

// Add services
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddOperationTransformer<BearerSecurityRequirementTransformer>();
});

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

// Authentication
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var jwtOptions = jwtSection.Get<JwtOptions>()
    ?? throw new InvalidOperationException("JWT configuration is missing");

if (string.IsNullOrWhiteSpace(jwtOptions.Issuer)
    || string.IsNullOrWhiteSpace(jwtOptions.Audience))
{
    throw new InvalidOperationException(
        "JWT issuer and audience must be configured");
}

if (string.IsNullOrWhiteSpace(jwtOptions.Key)
    || Encoding.UTF8.GetByteCount(jwtOptions.Key) < 32)
{
    throw new InvalidOperationException(
        "JWT key must be configured and contain at least 32 bytes");
}

builder.Services.Configure<JwtOptions>(jwtSection);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents { OnTokenValidated = AccountSecurityRegistration.ValidateSession };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddAccountRateLimits();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// Local browser frontend; production origins must be explicitly configured.
var frontendOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
if (builder.Environment.IsDevelopment())
{
    frontendOrigins = frontendOrigins.Concat(new[] { "http://localhost:5173", "http://127.0.0.1:5173" }).Distinct().ToArray();
}
frontendOrigins = frontendOrigins.Concat(builder.Configuration.GetSection("Cors:AllowedNativeOrigins").Get<string[]>() ?? []).Distinct().ToArray();
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
{
    if (frontendOrigins.Length > 0)
    {
        policy.WithOrigins(frontendOrigins).AllowAnyHeader().AllowAnyMethod();
    }
}));

// Dependency Injection
builder.Services.AddTransient<ICompanyManager, CompanyManager>();
builder.Services.AddScoped<IUserManager, UserManager>();
builder.Services.AddScoped<ICompanyAccessService, CompanyAccessService>();
builder.Services.AddScoped<ICourseManager, CourseManager>();
builder.Services.AddScoped<ILeadSourceManager, LeadSourceManager>();
builder.Services.AddScoped<ILeadManager, LeadManager>();
builder.Services.AddScoped<ApplicantManager>();
builder.Services.AddScoped<FollowUpApi.Features.Workspace.WorkspaceManager>();
builder.Services.AddScoped<FollowUpApi.Features.Education.EducationManager>();
builder.Services.AddSingleton(TimeProvider.System);
var reminderProtection = builder.Services.AddDataProtection().SetApplicationName("FollowUp.Reminders");
if (!string.IsNullOrWhiteSpace(builder.Configuration["Reminders:KeyRingPath"]))
    reminderProtection.PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["Reminders:KeyRingPath"]!));
if (!string.IsNullOrWhiteSpace(builder.Configuration["DataProtection:CertificateThumbprint"]))
    reminderProtection.ProtectKeysWithCertificate(builder.Configuration["DataProtection:CertificateThumbprint"]!);
builder.Services.AddHttpClient("ReminderPush", client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IPushTransport, WebPushTransport>();
builder.Services.AddScoped<ReminderEngine>();
builder.Services.AddScoped<ReminderManager>();
builder.Services.AddScoped<CaptureManager>();
builder.Services.AddSingleton<MerchantSettings>();
builder.Services.AddScoped<FinanceManager>();
builder.Services.AddScoped<OperationRecovery>();
builder.Services.AddSingleton<CloudSecrets>();
builder.Services.AddScoped<WhatsAppManager>();
builder.Services.AddScoped<AutomationManager>();
builder.Services.AddScoped<OutcomeReports>();
builder.Services.AddScoped<InstituteManager>();
builder.Services.AddHostedService<AutomationWorker>();
builder.Services.AddScoped<WhatsAppProcessor>();
builder.Services.AddScoped<IWhatsAppCloud, WhatsAppCloud>();
builder.Services.AddHttpClient("WhatsAppCloud", c => c.Timeout = TimeSpan.FromSeconds(25))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHostedService<WhatsAppWorker>();
builder.Services.AddScoped<PaymentProcessor>();
builder.Services.AddScoped<IRazorpayAdapter, RazorpayAdapter>();
builder.Services.AddHttpClient("Razorpay", client => client.Timeout = TimeSpan.FromSeconds(25))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHostedService<PaymentWorker>();
builder.Services.AddSingleton<ReminderWorkerHealth>();
builder.Services.AddHostedService<ReminderWorker>();
builder.Services.AddScoped<FollowUpApi.Features.DataTransfer.ImportManager>();
builder.Services.AddScoped<ApplicantCompatibility>();
builder.Services.AddScoped<IFollowUpManager, FollowUpManager>();
builder.Services.AddScoped<IDashboardManager, DashboardManager>();
builder.Services.AddScoped<IAuthManager, AuthManager>();
builder.Services.AddSingleton<ITokenService, JwtTokenService>();
builder.Services.AddSingleton<RecoveryDelivery>();
builder.Services.AddScoped<AccountRecoveryManager>();
builder.Services.AddSingleton<RecoveryQueue>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<RecoveryQueue>());

var app = builder.Build();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Services.GetRequiredService<RecoveryDelivery>().Validate();
PhoneIdentity.Parse("", PhoneIdentity.DefaultRegion(builder.Configuration));
if (args.Contains("--backfill-applicants"))
{
    using var scope = app.Services.CreateScope();
    var report = await scope.ServiceProvider.GetRequiredService<ApplicantCompatibility>().BackfillAsync(100, CancellationToken.None);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report));
    return;
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl = "no-store";
    if (!app.Environment.IsDevelopment() && !context.Request.IsHttps && context.Request.Path != "/health/live")
    {
        context.Response.StatusCode = 426;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "HTTPS is required.", traceId = context.TraceIdentifier });
        return;
    }
    try { await next(context); }
    catch (BadHttpRequestException exception) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Invalid request format. Check required JSON fields, ISO-8601 dates, GUIDs and numeric pagination values."
        });
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
    catch (Exception exception) when (!context.Response.HasStarted)
    {
        var conflict = DatabaseConflict.IsConcurrentWrite(exception);
        context.Response.StatusCode = conflict ? 409 : 500;
        // Never log request bodies, tokens, query strings or exception messages with provider/database secrets.
        app.Logger.LogError("Request failed ({ErrorType}); trace {TraceId}", exception.GetType().Name, context.TraceIdentifier);
        await context.Response.WriteAsJsonAsync(new { success = false, message = conflict ? "Record changed. Refresh before retrying." : "Something went wrong. Retry or contact your administrator with the reference.", traceId = context.TraceIdentifier });
    }
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Register Endpoints
app.MapCompanyOnboardEndpont();
app.MapCompanyEndpoints();
app.MapUpdateCompanyEndpoint();
app.MapUpdateProfileEndpoint();
app.MapLoginEndpoint();
app.MapAccountRecoveryEndpoints();
app.MapCurrentUserEndpoint();
app.MapChangePasswordEndpoint();
app.MapCompanyUserEndpoints();
app.MapCourseEndpoints();
app.MapLeadSourceEndpoints();
app.MapLeadEndpoints();
app.MapApplicantEndpoints();
FollowUpApi.Features.Workspace.WorkspaceEndpoints.MapWorkspaceEndpoints(app);
FollowUpApi.Features.Education.EducationEndpoints.MapEducationEndpoints(app);
app.MapReminderEndpoints();
app.MapCaptureEndpoints();
app.MapFinanceEndpoints();
app.MapOperationRecovery();
app.MapWhatsAppEndpoints();
app.MapAutomationEndpoints();
app.MapReportingEndpoints();
app.MapInstituteEndpoints();
app.MapReleaseOperations();
FollowUpApi.Features.DataTransfer.DataTransferEndpoints.MapDataTransferEndpoints(app);
app.MapFollowUpEndpoints();
app.MapDashboardEndpoints();
app.Run();
