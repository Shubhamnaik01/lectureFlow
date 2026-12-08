using System.Threading.RateLimiting;
using LectureFlow.Api.Data;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var bootstrap = args.Contains("--bootstrap-admin");
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--bootstrap-admin").ToArray());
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
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddProblemDetails();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<TimetableService>();
builder.Services.AddScoped<ResourceService>();
builder.Services.AddScoped<LectureService>();
builder.Services.AddScoped<AdminProvisioning>();

var app = builder.Build();
if (bootstrap)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AdminProvisioning>().RunAsync();
    return;
}

app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    if (!app.Environment.IsDevelopment() && !context.Request.IsHttps)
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
    if (context.User.Identity?.IsAuthenticated == true && !context.Request.Path.StartsWithSegments("/api/auth"))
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
app.MapFallback("/api/{**path}", () => Results.NotFound());
if (servesFrontend)
    app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

public partial class Program { }
