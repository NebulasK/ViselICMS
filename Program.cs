
using DocumentFormat.OpenXml.Drawing.Charts;
using DocumentFormat.OpenXml.Spreadsheet;
using ICMS.Filters;
using ICMS.Services;
using ITfoxtec.Identity.Saml2;
using ITfoxtec.Identity.Saml2.MvcCore.Configuration;
using Microsoft.AspNetCore.Mvc;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Set application port
//builder.WebHost.UseUrls("http://0.0.0.0:4258");

builder.Host.UseWindowsService();

// ============================================================
// KESTREL SERVER HEADER
// ============================================================
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
});

// ============================================================
// MVC
// ============================================================
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<ActivityLogFilter>();
});

// ============================================================
// HTTP CLIENT
// ============================================================
builder.Services.AddHttpClient();

// ============================================================
// YARP REVERSE PROXY - CAMERA STREAMING
// ============================================================
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// ============================================================
// SESSION
// ============================================================
builder.Services.AddDistributedMemoryCache();

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.Name = ".ICMS.Session";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

// ============================================================
// SAML
// ============================================================
builder.Services.AddSaml2();

builder.Services.AddSingleton(sp =>
{
    var config = new Saml2Configuration();

    config.Issuer = builder.Configuration["Saml2:Issuer"];

    config.SingleSignOnDestination = new Uri(
        builder.Configuration["Saml2:SingleSignOnDestination"]
        ?? throw new InvalidOperationException(
            "Saml2:SingleSignOnDestination is not configured."));

    config.SingleLogoutDestination = new Uri(
        builder.Configuration["Saml2:SingleLogoutDestination"]
        ?? throw new InvalidOperationException(
            "Saml2:SingleLogoutDestination is not configured."));

    return config;
});

builder.Services.Configure<Saml2Configuration>(
    builder.Configuration.GetSection("Saml2"));

// ============================================================
// APPLICATION SERVICES
// ============================================================
builder.Services.AddScoped<ClientService>();
builder.Services.AddScoped<ActivityLogger>();
builder.Services.AddSingleton<Aes256DecryptionService>();

// ============================================================
// AUTH TOKEN SERVICE
// ============================================================
builder.Services.AddSingleton<AuthTokenService>();
builder.Services.AddSingleton<EncryptionService>();

// ============================================================
// RATE LIMITING - BRUTE FORCE PROTECTION
// ============================================================
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("LoginRateLimit", httpContext =>
    {
        string ipAddress =
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            ipAddress,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// ============================================================
// BUILD
// ============================================================
var app = builder.Build();

// ============================================================
// ERROR HANDLING
// ============================================================
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// ============================================================
// HTTPS
// ============================================================
//app.UseHttpsRedirection();

// ============================================================
// SECURITY HEADERS
// ============================================================
app.Use(async (context, next) =>
{
    context.Response.Headers.Remove("Server");
    context.Response.Headers.Remove("X-Powered-By");

    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] =
        "strict-origin-when-cross-origin";

    context.Response.Headers["Permissions-Policy"] =
        "camera=(), microphone=(), geolocation=()";

    string connectSrc;

    if (app.Environment.IsDevelopment())
    {
        connectSrc =
            "connect-src 'self' " +
            "https://cdn.jsdelivr.net " +
            "http://localhost:* " +
            "https://localhost:* " +
            "ws://localhost:* " +
            "wss://localhost:*; ";
    }
    else
    {
        connectSrc = "connect-src 'self'; ";
    }

    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; " +

        "script-src 'self' " +
        "'unsafe-inline' " +
        "'unsafe-eval' " +
        "https://code.jquery.com " +
        "https://cdn.jsdelivr.net " +
        "https://cdn.datatables.net; " +

        "style-src 'self' " +
        "'unsafe-inline' " +
        "https://cdn.jsdelivr.net " +
        "https://cdn.datatables.net; " +

        "img-src 'self' data: blob:; " +

        "font-src 'self' data: " +
        "https://cdn.jsdelivr.net " +
        "https://cdn.datatables.net; " +

        // Allow external camera iframe
        "frame-src 'self' http://123.252.204.150:4257; " +

        // Allow same-origin media and blob streams
        "media-src 'self' blob:; " +

        connectSrc +

        "frame-ancestors 'self';";

    await next();
});

// ============================================================
// WEBSOCKETS
// ============================================================
app.UseWebSockets();

// ============================================================
// STATIC FILES
// ============================================================
app.UseStaticFiles();

// ============================================================
// ROUTING
// ============================================================
app.UseRouting();

// ============================================================
// SESSION
// ============================================================
app.UseSession();

// ============================================================
// RATE LIMITING
// ============================================================
app.UseRateLimiter();

// ============================================================
// AUTHORIZATION
// ============================================================
app.UseAuthorization();

// ============================================================
// CAMERA STREAM REVERSE PROXY
// ============================================================
app.MapReverseProxy();

// ============================================================
// DEFAULT MVC ROUTE
// ============================================================
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}");

// ============================================================
// RUN
// ============================================================
app.Run();
