using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using OneClickDeploy.Core;
using OneClickDeploy.Web;

var builder = WebApplication.CreateBuilder(args);

var opt = builder.Configuration.GetSection("Deployment").Get<DeployOptions>() ?? new DeployOptions();
var dataDir = Path.GetFullPath(builder.Configuration["Storage:DataDirectory"] ?? "data", builder.Environment.ContentRootPath);
var uploadsDir = Path.Combine(dataDir, "uploads");
Directory.CreateDirectory(uploadsDir);

const long MaxUploadBytes = 50L * 1024 * 1024;

builder.Services.AddSingleton(opt);
builder.Services.AddSingleton(new Db(Path.Combine(dataDir, "oneclick.db")));
builder.Services.AddSingleton(sp => new DeploymentService(
    sp.GetRequiredService<Db>(), opt, dataDir, builder.Environment.ContentRootPath,
    sp.GetRequiredService<ILogger<DeploymentService>>()));

builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = MaxUploadBytes + 1024 * 1024);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = MaxUploadBytes + 1024 * 1024);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "oneclick.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

// Deployed (untrusted) sites: served sandboxed so their JavaScript cannot touch the dashboard session.
var svc0 = app.Services.GetRequiredService<DeploymentService>();
Directory.CreateDirectory(svc0.SitesRoot);
var sitesProvider = new PhysicalFileProvider(svc0.SitesRoot);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = sitesProvider, RequestPath = "/sites" });
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = sitesProvider,
    RequestPath = "/sites",
    OnPrepareResponse = c =>
        c.Context.Response.Headers["Content-Security-Policy"] = "sandbox allow-scripts allow-forms allow-popups"
});

app.UseAuthentication();
app.UseAuthorization();

static long UserId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

static Task SignIn(HttpContext ctx, long id, string name)
{
    var identity = new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Name, name)],
        CookieAuthenticationDefaults.AuthenticationScheme);
    return ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
}

object ToDto(DeploymentRow d, bool withLog) => new
{
    d.Id,
    websiteName = d.SiteName,
    d.OriginalFile,
    d.Mode,
    d.Status,
    websiteUrl = d.Url,
    d.Message,
    webServer = d.WebServer ?? "IIS",
    hostingPlatform = d.Platform,
    deploymentMethod = "Automated",
    d.CreatedAt,
    d.FinishedAt,
    log = withLog ? d.Log : null
};

// ------------------------------------------------------------------ auth

var auth = app.MapGroup("/api/auth");

auth.MapPost("/register", async (AuthBody body, Db db, HttpContext ctx) =>
{
    var username = body.Username?.Trim() ?? "";
    var password = body.Password ?? "";
    if (!Regex.IsMatch(username, "^[A-Za-z0-9_]{3,30}$"))
        return Results.BadRequest(new { error = "Username must be 3-30 letters, digits or underscores." });
    if (password.Length < 8 || password.Length > 128)
        return Results.BadRequest(new { error = "Password must be 8-128 characters." });

    var id = db.CreateUser(username, PasswordHasher.Hash(password));
    if (id < 0) return Results.Conflict(new { error = "That username is already taken." });
    await SignIn(ctx, id, username);
    return Results.Ok(new { username });
});

auth.MapPost("/login", async (AuthBody body, Db db, HttpContext ctx) =>
{
    var user = db.GetUser(body.Username?.Trim() ?? "");
    if (user is null || !PasswordHasher.Verify(body.Password ?? "", user.PasswordHash))
        return Results.Json(new { error = "Invalid username or password." }, statusCode: 401);
    await SignIn(ctx, user.Id, user.Username);
    return Results.Ok(new { username = user.Username });
});

auth.MapPost("/logout", async (HttpContext ctx) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Ok();
});

auth.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new { username = user.Identity!.Name }))
    .RequireAuthorization();

// ------------------------------------------------------------------ config + deployments

app.MapGet("/api/config", () => Results.Ok(new
{
    modes = opt.AllowedModes,
    defaultMode = opt.DefaultMode,
    instanceTypes = opt.AllowedInstanceTypes,
    maxUploadMb = MaxUploadBytes / (1024 * 1024)
})).RequireAuthorization();

app.MapPost("/api/deployments", async (HttpRequest request, ClaimsPrincipal user, Db db, DeploymentService svc) =>
{
    if (!request.HasFormContentType) return Results.BadRequest(new { error = "Expected a multipart form upload." });
    var form = await request.ReadFormAsync();

    var file = form.Files["file"];
    if (file is null || file.Length == 0) return Results.BadRequest(new { error = "Choose a ZIP file to upload." });
    if (file.Length > MaxUploadBytes) return Results.BadRequest(new { error = "ZIP is larger than 50 MB." });
    if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Only .zip files are accepted." });

    var modeText = form["mode"].ToString();
    if (string.IsNullOrWhiteSpace(modeText)) modeText = opt.DefaultMode;
    if (!opt.AllowedModes.Contains(modeText, StringComparer.OrdinalIgnoreCase) ||
        !Enum.TryParse<DeploymentMode>(modeText, true, out var mode))
        return Results.BadRequest(new { error = "That hosting mode is not enabled on this server." });

    var instanceType = form["instanceType"].ToString();
    if (string.IsNullOrWhiteSpace(instanceType)) instanceType = opt.AllowedInstanceTypes.FirstOrDefault() ?? "t3.micro";
    if (!opt.AllowedInstanceTypes.Contains(instanceType))
        return Results.BadRequest(new { error = "Instance type not allowed." });

    var rawName = form["siteName"].ToString();
    var site = SiteNameHelper.Sanitize(string.IsNullOrWhiteSpace(rawName) ? Path.GetFileNameWithoutExtension(file.FileName) : rawName);
    if (site.Length == 0) return Results.BadRequest(new { error = "Could not derive a valid website name." });

    var userId = UserId(user);
    var owner = db.SiteOwner(site);
    if (owner is not null && owner != userId)
        return Results.Conflict(new { error = $"The website name '{site}' is already used by another user." });

    var zipPath = Path.Combine(uploadsDir, Guid.NewGuid().ToString("N") + ".zip");
    await using (var fs = File.Create(zipPath)) await file.CopyToAsync(fs);

    var id = db.CreateDeployment(userId, site, Path.GetFileName(file.FileName), zipPath, mode.ToString());
    db.AppendLog(id, $"[{DateTime.Now:HH:mm:ss}] Upload received: {file.FileName} ({file.Length:N0} bytes), mode {mode}");
    svc.Enqueue(new DeployJob(id, site, zipPath, mode, $"{request.Scheme}://{request.Host}", instanceType));
    return Results.Accepted($"/api/deployments/{id}", new { id, siteName = site });
}).RequireAuthorization();

app.MapGet("/api/deployments", (ClaimsPrincipal user, Db db) =>
    Results.Ok(db.List(UserId(user)).Select(d => ToDto(d, false)))).RequireAuthorization();

app.MapGet("/api/deployments/{id:long}", (long id, ClaimsPrincipal user, Db db) =>
{
    var d = db.Get(id, UserId(user));
    return d is null ? Results.NotFound() : Results.Ok(ToDto(d, true));
}).RequireAuthorization();

app.MapDelete("/api/deployments/{id:long}", (long id, ClaimsPrincipal user, Db db, DeploymentService svc) =>
{
    var d = db.Get(id, UserId(user));
    if (d is null) return Results.NotFound();
    if (d.Status is "Queued" or "Running") return Results.Conflict(new { error = "Deployment is still running." });

    var logs = new List<string>();
    if (Enum.TryParse<DeploymentMode>(d.Mode, out var mode) && d.Status == "Successful")
        svc.Remove(new DeployJob(d.Id, d.SiteName, "", mode, "", opt.AllowedInstanceTypes.FirstOrDefault() ?? "t3.micro"), logs.Add);

    var zip = db.GetZipPath(id);
    if (zip is not null && File.Exists(zip)) File.Delete(zip);
    db.Delete(id);
    return Results.Ok(new { removed = true, log = logs });
}).RequireAuthorization();

app.MapFallback("/api/{**rest}", () => Results.NotFound(new { error = "Not found" }));

app.Run();

public record AuthBody(string? Username, string? Password);

public partial class Program;
