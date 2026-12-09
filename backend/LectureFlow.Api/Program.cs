using System.Threading.RateLimiting;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LectureFlow.Api.Data;
using LectureFlow.Api.Controllers;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

static bool InsideDirectory(string path, string directory)
{
    var relative = Path.GetRelativePath(directory, path);
    return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
        !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}

static bool IsLivenessRequest(HttpContext context) =>
    HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/health/live";

var bootstrap = args.Contains("--bootstrap-admin");
var resetAdminPassword = args.Contains("--reset-admin-password");
if (bootstrap && resetAdminPassword)
    throw new InvalidOperationException("Choose one administrator CLI command.");
var builder = WebApplication.CreateBuilder(args.Where(arg => arg is not "--bootstrap-admin" and not "--reset-admin-password").ToArray());
var renderModeValue = builder.Configuration["Hosting:RenderEdgeHttps"];
if (!string.IsNullOrWhiteSpace(renderModeValue) && !bool.TryParse(renderModeValue, out _))
    throw new InvalidOperationException("Hosting:RenderEdgeHttps must be true or false.");
var renderEdgeHttps = bool.TryParse(renderModeValue, out var enabled) && enabled;
var sharedLoginLimitValue = builder.Configuration["Hosting:RenderSharedLoginPermitLimit"];
if (!renderEdgeHttps && !string.IsNullOrWhiteSpace(sharedLoginLimitValue))
    throw new InvalidOperationException("Hosting:RenderSharedLoginPermitLimit requires Render edge HTTPS mode.");
if (renderEdgeHttps && (!builder.Environment.IsProduction() ||
    builder.Configuration["RENDER"] != "true" || builder.Configuration["RENDER_SERVICE_TYPE"] != "web"))
    throw new InvalidOperationException("Render edge HTTPS mode requires a Production Render web service.");
var sharedLoginLimit = 10;
if (renderEdgeHttps && !string.IsNullOrWhiteSpace(sharedLoginLimitValue) &&
    (!int.TryParse(sharedLoginLimitValue, out sharedLoginLimit) || sharedLoginLimit is < 1 or > 20))
    throw new InvalidOperationException("Hosting:RenderSharedLoginPermitLimit must be between 1 and 20.");
var connection = builder.Configuration.GetConnectionString("LectureFlow");
if (!EF.IsDesignTime)
{
    try
    {
        var settings = new NpgsqlConnectionStringBuilder(connection);
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.Database))
            throw new ArgumentException();
    }
    catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
    {
        throw new InvalidOperationException("Configure ConnectionStrings:LectureFlow with a valid host and database.");
    }
}
builder.Services.AddDbContext<LectureFlowDbContext>(options => options.UseNpgsql(connection));
var trustedProxyValues = builder.Configuration.GetSection("ReverseProxy:KnownProxies").GetChildren()
    .Select(entry => entry.Value).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
var trustedProxies = new List<IPAddress>();
foreach (var value in trustedProxyValues)
{
    if (!IPAddress.TryParse(value, out var address))
        throw new InvalidOperationException("ReverseProxy:KnownProxies must contain IP addresses.");
    trustedProxies.Add(address);
}
if (renderEdgeHttps && (trustedProxies.Count > 0 ||
    string.Equals(builder.Configuration["FORWARDEDHEADERS_ENABLED"], "true", StringComparison.OrdinalIgnoreCase) ||
    string.Equals(builder.Configuration["ASPNETCORE_FORWARDEDHEADERS_ENABLED"], "true", StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("Render edge HTTPS mode cannot use forwarded-header processing or trusted proxies.");
if (trustedProxies.Count > 0)
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var address in trustedProxies) options.KnownProxies.Add(address);
    });

var keyDirectory = builder.Configuration["DataProtection:KeyDirectory"];
if (!string.IsNullOrWhiteSpace(keyDirectory))
{
    if (!Path.IsPathFullyQualified(keyDirectory) || !Directory.Exists(keyDirectory) ||
        InsideDirectory(keyDirectory, builder.Environment.ContentRootPath))
        throw new InvalidOperationException("DataProtection:KeyDirectory must be an existing directory outside the application.");
    var keys = builder.Services.AddDataProtection().SetApplicationName("LectureFlow");
    keys.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));

    var certificatePath = builder.Configuration["DataProtection:CertificatePath"];
    var certificatePassword = builder.Configuration["DataProtection:CertificatePassword"];
    if (!builder.Environment.IsDevelopment() &&
        (string.IsNullOrWhiteSpace(certificatePath) || string.IsNullOrEmpty(certificatePassword)))
        throw new InvalidOperationException("Configure a Data Protection certificate for the production key directory.");
    if (!string.IsNullOrWhiteSpace(certificatePath))
    {
        if (!Path.IsPathFullyQualified(certificatePath) || !File.Exists(certificatePath) ||
            InsideDirectory(certificatePath, builder.Environment.ContentRootPath))
            throw new InvalidOperationException("DataProtection:CertificatePath must be an existing file outside the application.");
        try { keys.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(certificatePath, certificatePassword)); }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("The Data Protection certificate could not be loaded.");
        }
    }
}
var securePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
builder.Services.AddLectureFlowIdentity(securePolicy);
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "LectureFlow.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = securePolicy;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        renderEdgeHttps ? "render-shared" : context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = renderEdgeHttps ? sharedLoginLimit : 10,
            Window = TimeSpan.FromMinutes(1)
        }));
});
builder.Services.AddProblemDetails();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<TimetableService>();
builder.Services.AddScoped<ResourceService>();
builder.Services.AddScoped<LectureService>();
builder.Services.AddScoped<AdminProvisioning>();
builder.Services.AddScoped<AdminPasswordReset>();

var app = builder.Build();
if (bootstrap)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AdminProvisioning>().RunAsync();
    return;
}
if (resetAdminPassword)
{
    try
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AdminPasswordReset>().RunAsync();
        Console.WriteLine("Administrator password reset completed.");
    }
    catch (Exception)
    {
        // This CLI command must not print credentials, tokens or connection details.
        Console.Error.WriteLine("Administrator password reset failed. Verify the target, password policy and database access.");
        Environment.ExitCode = 1;
    }
    return;
}

app.UseExceptionHandler();
if (renderEdgeHttps)
    app.Use((context, next) =>
    {
        // Render Free routes public traffic through its HTTPS-enforcing edge.
        // Do not use caller-supplied forwarding headers as evidence of scheme or client IP.
        context.Request.Scheme = "https";
        return next(context);
    });
if (trustedProxies.Count > 0) app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    // Render's internal HTTP probe may not carry browser forwarding headers.
    app.UseWhen(context => !IsLivenessRequest(context), branch => branch.UseHttpsRedirection());
}
app.Use(async (context, next) =>
{
    if (!app.Environment.IsDevelopment() && !context.Request.IsHttps && !IsLivenessRequest(context))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    if (context.Request.Path.StartsWithSegments("/api"))
        headers.CacheControl = "no-store";
    await next();
});
var servesFrontend = File.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html"));
if (servesFrontend)
    app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var controller = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
    if (context.User.Identity?.IsAuthenticated == true &&
        controller is not null && controller.ControllerTypeInfo.AsType() != typeof(AuthController))
    {
        var manager = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<LectureFlow.Api.Models.ApplicationUser>>();
        var user = await manager.GetUserAsync(context.User);
        if (user?.MustChangePassword == true)
        {
            context.Response.StatusCode = 403;
            return;
        }
    }
    await next();
});
app.MapControllers();
app.MapFallback("/api/{**path}", () => Results.NotFound()).AllowAnonymous();
if (servesFrontend)
    app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

public partial class Program { }
