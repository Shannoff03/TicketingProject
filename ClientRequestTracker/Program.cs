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

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------
// Options
// ---------------------------------------------------------------------
builder.Services.Configure<SlaOptions>(builder.Configuration.GetSection("Sla"));
builder.Services.Configure<AttachmentOptions>(builder.Configuration.GetSection("Attachments"));

var maxUpload = builder.Configuration.GetValue<long?>("Attachments:MaxFileSizeBytes") ?? 20 * 1024 * 1024;
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUpload * 5);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = maxUpload * 5;
    k.AddServerHeader = false;
});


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
            if (info == null || !info.IsActive || info.SecurityStamp.ToString() != stampClaim || info.Role != roleClaim)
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
    o.AddPolicy(Policies.SlaGenerator, p => p.AddRequirements(new PermissionRequirement(Permissions.SlaGenerator)));
    // Every page requires a signed-in user unless marked [AllowAnonymous].
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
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
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "SAMEORIGIN");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.Append("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    // 'unsafe-inline' is needed because several views use inline <script> blocks and handlers.
    // No script is loaded from a CDN (chart.js is in wwwroot/lib). The policy limits script, style and font hosts, and blocks plugins, framing, <base> and foreign form posts.
    // blob:/data: cover the SLA preview (docx-preview draws images and fonts from blob URLs).
    context.Response.Headers.Append("Content-Security-Policy",
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://cdn.jsdelivr.net; " +
        "font-src 'self' data: blob: https://fonts.gstatic.com https://cdn.jsdelivr.net; " +
        "img-src 'self' data: blob:; connect-src 'self'; object-src 'none'; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'self'");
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
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Anonymous on purpose: returns only Healthy/Unhealthy, no details.
app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
