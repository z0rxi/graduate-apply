using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Endpoints;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var env = builder.Environment;
var services = builder.Services;

/* ---------- settings ---------- */
services.Configure<AdmissionsOptions>(config.GetSection("Admissions"));
services.Configure<StorageOptions>(config.GetSection("Storage"));
services.Configure<EmailOptions>(config.GetSection("Email"));
services.Configure<OcrOptions>(config.GetSection("Ocr"));
services.Configure<SeedOptions>(config.GetSection("Seed"));
services.Configure<BootstrapAdminOptions>(config.GetSection("Staff:BootstrapAdmin"));

var storageRoot = Path.GetFullPath(Path.Combine(env.ContentRootPath, config["Storage:Root"] ?? "App_Data"));
Directory.CreateDirectory(storageRoot);

/* ---------- services ---------- */
services.AddSingleton(TimeProvider.System);
services.AddSingleton<AdmissionsClock>();
services.AddSingleton<FileStore>();
services.AddSingleton<IDocumentReader, DemoDocumentReader>();   // TODO: the real OCR service
services.AddScoped<VerificationCodes>();
services.AddSingleton<IPasswordHasher<Applicant>, PasswordHasher<Applicant>>();
services.AddSingleton<IPasswordHasher<StaffUser>, PasswordHasher<StaffUser>>();
// Real email only outside development and tests (or when Email:AllowInDevelopment is set on purpose):
// elsewhere messages, codes included, are written to the server log instead.
var realEmail = config.GetSection("Email").Get<EmailOptions>() is { LogsOnly: false }
    && (!(env.IsDevelopment() || env.IsEnvironment("Testing")) || config.GetValue<bool>("Email:AllowInDevelopment"));
if (realEmail) services.AddSingleton<IEmailSender, SmtpEmailSender>();
else
{
    services.AddSingleton<IEmailSender, LogEmailSender>();
    services.PostConfigure<EmailOptions>(o => o.Mode = "Log");
}

/* ---------- the admissions workflow ---------- */
services.AddHttpContextAccessor();
services.AddScoped<RequestState>();
services.AddScoped<AccessService>();
services.AddScoped<WorkflowConfigService>();
services.AddScoped<NotificationService>();
services.AddScoped<NotificationDispatcher>();
services.AddScoped<WorkflowService>();
services.AddScoped<WorkflowViews>();
services.AddScoped<DashboardService>();
if (config.GetValue("Workflow:BackgroundJobs", !env.IsEnvironment("Testing"))) services.AddHostedService<WorkflowBackgroundService>();
services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Database: SQLite by default (a file under Storage:Root); "SqlServer" for production.
var connection = config.GetConnectionString("Default");
if (string.Equals(config["Database:Provider"], "SqlServer", StringComparison.OrdinalIgnoreCase))
{
    services.AddDbContext<AppDbContext, SqlServerAppDbContext>(o => o.UseSqlServer(connection));
}
else
{
    var sqlite = new SqliteConnectionStringBuilder(string.IsNullOrWhiteSpace(connection) ? "Data Source=graduate-apply.db" : connection);
    sqlite.DataSource = Path.Combine(storageRoot, sqlite.DataSource);   // relative paths are inside Storage:Root
    services.AddDbContext<AppDbContext, SqliteAppDbContext>(o => o.UseSqlite(sqlite.ToString()));
}

// Keys that protect the sign-in cookies, kept so restarts do not sign everyone out.
services.AddDataProtection()
    .SetApplicationName("Aasu.GraduateApply")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(storageRoot, "keys")));

/* ---------- sign-in: applicants and staff have separate cookies ---------- */
var cookieSecure = env.IsDevelopment() || env.IsEnvironment("Testing") ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
void CookieDefaults(CookieAuthenticationOptions o, string name, TimeSpan lifetime)
{
    o.Cookie.Name = name;
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = cookieSecure;
    o.ExpireTimeSpan = lifetime;
    o.SlidingExpiration = true;
    // An API: answer 401/403 instead of redirecting to a sign-in page.
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
}

services.AddAuthentication()
    .AddCookie(Schemes.Applicant, o => CookieDefaults(o, "aasu-ga-applicant", TimeSpan.FromHours(8)))
    .AddCookie(Schemes.Staff, o =>
    {
        CookieDefaults(o, "aasu-ga-staff", TimeSpan.FromHours(8));
        // Deactivated accounts, role changes and new passwords end existing staff sessions at once.
        o.Events.OnValidatePrincipal = async c =>
        {
            var db = c.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var id = c.Principal!.UserId();
            var stamp = c.Principal!.FindFirstValue(ClaimNames.Stamp);
            if (!await db.Staff.AnyAsync(s => s.Id == id && s.IsActive && s.SecurityStamp == stamp))
            {
                c.RejectPrincipal();
                await c.HttpContext.SignOutAsync(Schemes.Staff);
            }
        };
    });

services.AddAuthorizationBuilder()
    .AddPolicy(Policies.ApplicantPending, p => p.AddAuthenticationSchemes(Schemes.Applicant).RequireAuthenticatedUser())
    .AddPolicy(Policies.Applicant, p => p.AddAuthenticationSchemes(Schemes.Applicant).RequireAuthenticatedUser().RequireClaim(ClaimNames.Verified, "true"))
    // Any staff role (the two earlier role names stay accepted for sessions started before the upgrade).
    .AddPolicy(Policies.Staff, p => p.AddAuthenticationSchemes(Schemes.Staff).RequireAuthenticatedUser()
        .RequireRole(Roles.All.Append(StaffRoles.Admin).Append(StaffRoles.Reviewer)))
    .AddPolicy(Policies.StaffAdmin, p => p.AddAuthenticationSchemes(Schemes.Staff).RequireAuthenticatedUser().RequireRole(Roles.SystemAdministrator))
    .AddPolicy(Policies.AnyUser, p => p.AddAuthenticationSchemes(Schemes.Applicant, Schemes.Staff).RequireAuthenticatedUser());

/* ---------- limits ---------- */
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    RateLimitPartition<string> PerClient(HttpContext c, int perMinute) => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1) });
    o.AddPolicy(RateLimits.Auth, c => PerClient(c, config.GetValue("RateLimits:AuthPerMinute", 20)));
    o.AddPolicy(RateLimits.Upload, c => PerClient(c, config.GetValue("RateLimits:UploadsPerMinute", 40)));
});
services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = Uploads.MaxBytes + 64 * 1024);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = Uploads.MaxBytes + 1024 * 1024);
services.AddProblemDetails();

var app = builder.Build();

/* ---------- pipeline ---------- */
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (context, next) =>
{
    var h = context.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "same-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        var h = c.Context.Response.Headers;
        h.CacheControl = "no-cache";   // revalidate, so a new release shows at once
        if (c.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            h.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
                "font-src 'self' https://fonts.gstatic.com; img-src 'self' data: blob:; connect-src 'self'; frame-ancestors 'none'; " +
                "base-uri 'self'; form-action 'self'; object-src 'none'";
    },
});

// Cross-site request forgery: every state-changing API call must carry this header. Browsers only let
// same-origin scripts add it (cross-origin requests would need a CORS preflight, which is never allowed).
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
        && context.Request.Headers["X-Requested-With"] != "fetch")
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = "missingHeader" });
        return;
    }
    await next();
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapApplicantApi();
app.MapAdminApi();
app.MapWorkflowApi();
app.MapAdministrationApi();
app.MapGet("/api/config", (Microsoft.Extensions.Options.IOptions<EmailOptions> email) =>
    Results.Ok(new { codesInServerLog = email.Value.LogsOnly }));
app.MapGet("/admin", () => Results.Redirect("/admin.html"));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapFallback("/api/{**rest}", () => Results.NotFound(new { error = "notFound" }));

using (var scope = app.Services.CreateScope())
{
    await Seeder.RunAsync(scope.ServiceProvider);
}

app.Run();

public static class RateLimits
{
    public const string Auth = "auth";
    public const string Upload = "upload";
}

public partial class Program;
