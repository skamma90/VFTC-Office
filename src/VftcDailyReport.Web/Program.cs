using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using VftcDailyReport.Data;
using VftcDailyReport.Shared.Layout;
using VftcDailyReport.Shared.Services;
using VftcDailyReport.Web.Components;
using VftcDailyReport.Web.Services;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

// ── Database (SQL Server) ───────────────────────────────────────
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not set.");
services.AddDbContextFactory<AppDbContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
services.AddSingleton<UserStore>();
services.AddSingleton<CatalogStore>();
services.AddSingleton<EntryStore>();

// ── Sign-in: an HTTP-only cookie (the login page hands over through a one-time ticket) ──
services.AddMemoryCache();
services.AddSingleton<LoginTicketStore>();
services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "vftc.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // the office LAN runs on plain http
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.LoginPath = "/login";
        o.Events.OnRedirectToLogin = ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/hubs"))
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else
                ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        };
    });
services.AddAuthorization();
services.AddCascadingAuthenticationState();

// ── Blazor (interactive server) + SignalR live updates ──────────
services.AddRazorComponents().AddInteractiveServerComponents();
services.AddSignalR();
services.AddSingleton<RecordBroadcaster>();

// ── App services ───────────────────────────────────────────────
services.AddDailyReportUi();
services.AddScoped<WebSessionService>();
services.AddScoped<ISessionService>(sp => sp.GetRequiredService<WebSessionService>());
services.AddScoped<IEntryService, WebEntryService>();
services.AddScoped<IUserAdminService, WebUserAdminService>();
services.AddScoped<ICatalogService, WebCatalogService>();
services.AddScoped<IRecordEvents, WebRecordEvents>();
services.AddScoped<IFileHost, BrowserFileHost>();
services.AddScoped<IPreferenceStore, BrowserPreferenceStore>();
services.AddSingleton<NepalSambatService>();
services.AddSingleton<IOfficeDateService>(sp => sp.GetRequiredService<NepalSambatService>());
services.AddHttpClient(NepalSambatService.HttpClientName, c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; VFTC-DailyReport)");
});

services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

// ── Database: create / upgrade the schema, seed the starting items and तपसिल lines, make sure an admin exists ──
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<CatalogStore>().SeedAsync();
    await scope.ServiceProvider.GetRequiredService<UserStore>().EnsureAdminAsync(
        app.Configuration["Admin:Email"], app.Configuration["Admin:Password"]);
}

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(error => error.Run(async ctx =>
    {
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync("<!DOCTYPE html><html lang=\"ne\"><meta charset=\"utf-8\"><body style=\"font-family:sans-serif;padding:40px\">" +
            "<h2>समस्या आयो · Something went wrong</h2><p><a href=\"/\">गृह पृष्ठ · Home</a></p></body></html>");
    }));
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();

// Finishes a sign-in started on the login page: swaps the one-time ticket for the auth cookie.
app.MapGet("/auth/complete", async (HttpContext http, string? ticket, string? returnUrl, LoginTicketStore tickets, UserStore users) =>
{
    if (tickets.Redeem(ticket) is not { } userId || await users.GetActiveAsync(userId) is not { } user)
        return Results.Redirect("/login");

    var identity = new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.FullName),
        new Claim(ClaimTypes.Email, user.Email),
        new Claim(ClaimTypes.Role, user.Role.ToString()),
    ], CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));

    var target = string.IsNullOrEmpty(returnUrl) || !Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) || returnUrl.StartsWith("//")
        ? "/"
        : "/" + returnUrl.TrimStart('/');
    return Results.LocalRedirect(target);
});

app.MapGet("/auth/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
});

// Health check for Docker / monitoring (no sign-in needed).
var started = Stopwatch.StartNew();
app.MapGet("/api/health", async (IDbContextFactory<AppDbContext> dbFactory) =>
{
    bool dbOk;
    try
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        dbOk = await db.Database.CanConnectAsync();
    }
    catch
    {
        dbOk = false;
    }
    var body = new
    {
        status = dbOk ? "ok" : "degraded",
        uptimeSeconds = (long)started.Elapsed.TotalSeconds,
        timestamp = DateTime.UtcNow,
        db = dbOk ? "connected" : "disconnected",
    };
    return dbOk ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapHub<RecordsHub>("/hubs/records");

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(AppRouter).Assembly);

app.Run();
