using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Lumo.Api.Auth;
using Lumo.Api.Endpoints;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Email;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Properties;
using Lumo.Core.Resellers;
using Lumo.Core.Terms;
using Lumo.Documents;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Development.local.json", optional: true).AddEnvironmentVariables();
var config = builder.Configuration;
var services = builder.Services;

string Need(string key) => config[key] is { Length: > 0 } v ? v : throw new InvalidOperationException($"{key} ortam değişkeni tanımlı olmalıdır. Bkz. .env.example");

builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 20 * 1024 * 1024; });
services.AddSingleton(TimeProvider.System);
services.AddSingleton(new AppSettings(Need("PUBLIC_URL")));
services.AddSingleton(new SecretBox(Need("APP_SECRET")));
services.AddSingleton(new SmtpOptions(config["SMTP_HOST"], config.GetValue("SMTP_PORT", 587), config["SMTP_USER"], config["SMTP_PASSWORD"], config["SMTP_FROM"]));
services.AddSingleton<SmtpEmailSender>();
services.AddSingleton<IEmailSender>(p => p.GetRequiredService<SmtpEmailSender>());
services.AddHostedService<EmailWorker>();
services.AddScoped<AccessScope>();
services.AddScoped<CurrentUser>();
var connection = Need("DATABASE_URL");
services.AddDbContext<AppDb>(o => o.UseNpgsql(connection).UseSnakeCaseNamingConvention());
services.AddScoped<AuthService>();
services.AddScoped<UserService>();
services.AddScoped<RoleService>();
services.AddScoped<ResellerService>();
services.AddScoped<PackageService>();
services.AddScoped<PropertyService>();
services.AddScoped<FlatService>();
services.AddScoped<RecordCloser>();
services.AddScoped<ReadingQueue>();
services.AddScoped<ModemService>();
services.AddScoped<TermService>();
services.AddScoped<ExtraCostService>();
services.AddScoped<MeterSheetService>();
services.AddScoped<DocumentService>();
services.AddScoped<MonitorService>();

services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));
services.AddAuthentication(SessionAuthentication.SchemeName).AddScheme<AuthenticationSchemeOptions, SessionAuthentication>(SessionAuthentication.SchemeName, null);
services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
var authLimit = config.GetValue("AUTH_RATE_LIMIT", 20);
services.AddRateLimiter(o =>
{
    o.OnRejected = async (c, _) => await Problems.WriteAsync(c.HttpContext, 429, "too_many_requests", "Çok fazla deneme yapıldı. Lütfen bir dakika bekleyin.");
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "-",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authLimit, Window = TimeSpan.FromMinutes(1) }));
});
// Uygulama yalnızca Coolify'ın ters vekili arkasında yayınlanır; tek adım güvenilir.
services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();
app.UseForwardedHeaders();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    if (ctx.Request.IsHttps) h.StrictTransportSecurity = "max-age=31536000";
    if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
    await next();
});
app.UseProblems();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAccessRules();

app.MapGet("/health", async (AppDb db, CancellationToken ct) => await db.Database.CanConnectAsync(ct) ? Results.Ok("ok") : Results.StatusCode(503)).AllowAnonymous();
var api = app.MapGroup("/api/v1");
api.MapAuth();
api.MapManagement();
api.MapProperties();
api.MapModems();
api.MapTerms();
api.MapDocuments();
api.MapMonitor();
app.Map("/api/{**rest}", IResult () => throw AppException.NotFound("Adres")).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<AuthService>().EnsureFirstAdminAsync(config["ADMIN_EMAIL"], config["ADMIN_PASSWORD"], CancellationToken.None);
}
await app.RunAsync();

public sealed class EmailWorker(SmtpEmailSender sender) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => sender.RunAsync(stoppingToken);
}

public partial class Program;
