using System.Security.Claims;
using System.Threading.RateLimiting;
using ClientRequestTracker.Data;
using ClientRequestTracker.Infrastructure;
using ClientRequestTracker.Models;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------
// Options
// ---------------------------------------------------------------------
builder.Services.Configure<SlaOptions>(builder.Configuration.GetSection("Sla"));
builder.Services.Configure<AttachmentOptions>(builder.Configuration.GetSection("Attachments"));

// Ordinary requests are small. Only the actions that accept files raise this, with [RequestSizeLimit],
// so that a visitor who is not signed in cannot make the server read very large bodies.
const long MaxBodyBytes = 5 * 1024 * 1024;
var maxUpload = builder.Configuration.GetValue<long?>("Attachments:MaxFileSizeBytes") ?? 20 * 1024 * 1024;
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUpload * 5);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = MaxBodyBytes;
    k.AddServerHeader = false;
});
// The same limit when IIS hosts the app.
builder.Services.Configure<IISServerOptions>(o => o.MaxRequestBodySize = MaxBodyBytes);
// On HTTPS the form token cookie is sent only over HTTPS, like the sign-in cookie.
builder.Services.AddAntiforgery(o => o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);


// ---------------------------------------------------------------------
// Infrastructure
// ---------------------------------------------------------------------
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
});

builder.Services.AddSingleton<IDbConnectionFactory, SqlConnectionFactory>();
builder.Services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddSingleton<ISlaService, SlaService>();
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<ITicketRepository, TicketRepository>();
builder.Services.AddScoped<IDashboardRepository, DashboardRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<ITeamRepository, TeamRepository>();
builder.Services.AddScoped<ICompanyRepository, CompanyRepository>();
builder.Services.AddScoped<IAccountRequestRepository, AccountRequestRepository>();
builder.Services.AddScoped<IAccountRequestNotificationService, AccountRequestNotificationService>();
builder.Services.AddScoped<IPermissionRepository, PermissionRepository>();
builder.Services.AddScoped<ISlaRepository, SlaRepository>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();

// ---------------------------------------------------------------------
// Authentication (cookie) + authorization (role-based policies)
// ---------------------------------------------------------------------
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.Cookie.Name = "crt.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(10);
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = async ctx =>
        {
            // Sign out deactivated users / users whose role or password changed.
            var idClaim = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var stampClaim = ctx.Principal?.FindFirstValue(AppClaims.SecurityStamp);
            var roleClaim = ctx.Principal?.FindFirstValue(ClaimTypes.Role);
            if (!int.TryParse(idClaim, out var userId)) { ctx.RejectPrincipal(); return; }

            var users = ctx.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
            var info = await users.GetSecurityInfoAsync(userId);
            var sessionEnded = ctx.HttpContext.RequestServices.GetRequiredService<IMemoryCache>()
                .TryGetValue(AppClaims.EndedSessionKey(ctx.Principal?.FindFirstValue(AppClaims.SessionId)), out _);
            if (sessionEnded || info == null || !info.IsActive || info.SecurityStamp.ToString() != stampClaim || info.Role != roleClaim)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(Policies.AdminOnly, p => p.RequireRole(Roles.Admin));
    o.AddPolicy(Policies.ManageTickets, p => p.RequireRole(Roles.Admin, Roles.Manager));
    o.AddPolicy(Policies.WorkTickets, p => p.RequireRole(Roles.Admin, Roles.Manager, Roles.Agent));
    // Admin by default; more users get access through rows in dbo.UserPermissions.
    o.AddPolicy(Policies.SlaGenerator, p => p.RequireRole(Roles.Staff).AddRequirements(new PermissionRequirement(Permissions.SlaGenerator)));
    o.AddPolicy(Policies.ClientPortal, p => p.RequireRole(Roles.Client));
    // Every page requires a signed-in staff user unless it says otherwise. Client accounts are external,
    // so a new page stays closed to them until it opts in with Policies.ClientPortal or a plain [Authorize].
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireRole(Roles.Staff).Build();
});

// Brute-force protection on the login endpoint.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // The access-request form is anonymous; cap it so one client cannot flood dbo.AccountRequests.
    o.AddPolicy("register", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    // Stops someone at an unlocked computer, or with a stolen session, from guessing the current password.
    o.AddPolicy("password", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    // Tickets, replies and uploads from the client portal. Per address, because a whole company can share one.
    o.AddPolicy("portal", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
});

// Liveness/readiness probe for IIS, load balancers and monitors: GET /health -> "Healthy" or 503.
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    o.Filters.Add<ForcePasswordChangeFilter>();
});

var app = builder.Build();

// ---------------------------------------------------------------------
// Database bootstrap (idempotent)
// ---------------------------------------------------------------------
await DbInitializer.InitializeAsync(app.Services);

// ---------------------------------------------------------------------
// HTTP pipeline
// ---------------------------------------------------------------------
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/Error/{0}");

app.UseResponseCompression();

// Security Headers Middleware (OWASP defensive baseline)
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    // 'unsafe-inline' is needed because several views use inline <script> blocks and handlers.
    // No script is loaded from a CDN (chart.js is in wwwroot/lib). The policy limits script, style and font hosts, and blocks plugins, framing, <base> and foreign form posts.
    // blob:/data: cover the SLA preview (docx-preview draws images and fonts from blob URLs).
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://cdn.jsdelivr.net; " +
        "font-src 'self' data: blob: https://fonts.gstatic.com https://cdn.jsdelivr.net; " +
        "img-src 'self' data: blob:; connect-src 'self'; object-src 'none'; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'self'";
    // Pages, exports and downloads for a signed-in user must not stay in a browser or proxy cache.
    context.Response.OnStarting(() =>
    {
        if (context.User.Identity?.IsAuthenticated == true && !context.Response.Headers.ContainsKey("Cache-Control"))
            context.Response.Headers.CacheControl = "private, no-store";
        return Task.CompletedTask;
    });
    context.Response.Headers.Remove("Server");
    context.Response.Headers.Remove("X-Powered-By");
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter(); // after authentication, because the "password" limit counts per user
app.UseAuthorization();

app.MapStaticAssets();

// Anonymous on purpose: returns only Healthy/Unhealthy, no details.
app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
