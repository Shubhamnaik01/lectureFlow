using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

// This class gets its own temporary PostgreSQL cluster, never the development or Neon database.
public class AdminPasswordResetTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private static string Password() => Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a9!";
    private static string Email() => $"admin-{Guid.NewGuid():N}@example.test";

    private static async Task<ApplicationUser> CreateAccount(WebApplicationFactory<Program> factory,
        string email, string password, string role)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Name = "Reset test account", UserName = email, Email = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private static async Task<HttpResponseMessage> Login(HttpClient client, string email, string password)
    {
        var token = (await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/csrf"))!.RequestToken;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("X-CSRF-TOKEN", token);
        request.Content = JsonContent.Create(new LoginRequest(email, password));
        return await client.SendAsync(request);
    }

    private static async Task<(int ExitCode, string Output)> RunCommand(string connection, string email, string password)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(typeof(Program).Assembly.Location)!
        };
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--reset-admin-password");
        start.Environment["ConnectionStrings__LectureFlow"] = connection;
        start.Environment["ResetAdmin__Email"] = email;
        start.Environment["ResetAdmin__NewPassword"] = password;
        start.Environment["Hosting__RenderEdgeHttps"] = "false";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start reset CLI test.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output + await error);
    }

    [Fact]
    public async Task Cli_resets_only_the_administrator_password_clears_lockout_and_revokes_existing_cookie()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var email = Email();
        var oldPassword = Password();
        var newPassword = Password();
        await CreateAccount(factory, email, oldPassword, Roles.Admin);
        using var login = await Login(client, email, oldPassword);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        string originalName;
        string originalStamp;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var admin = (await users.FindByEmailAsync(email))!;
            originalName = admin.Name;
            originalStamp = await users.GetSecurityStampAsync(admin);
            Assert.True((await users.AccessFailedAsync(admin)).Succeeded);
            Assert.True((await users.AccessFailedAsync(admin)).Succeeded);
            Assert.True((await users.SetLockoutEndDateAsync(admin, DateTimeOffset.UtcNow.AddMinutes(10))).Succeeded);
        }
        using var stillSignedIn = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);

        var command = await RunCommand(fixture.ConnectionString, email, newPassword);
        Assert.Equal(0, command.ExitCode);
        Assert.Contains("Administrator password reset completed.", command.Output);
        Assert.DoesNotContain(newPassword, command.Output);
        Assert.DoesNotContain(oldPassword, command.Output);

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var admin = (await users.FindByEmailAsync(email))!;
            Assert.Equal(originalName, admin.Name);
            Assert.Equal(email, admin.Email);
            Assert.True(await users.IsInRoleAsync(admin, Roles.Admin));
            Assert.False(await users.CheckPasswordAsync(admin, oldPassword));
            Assert.True(await users.CheckPasswordAsync(admin, newPassword));
            Assert.Equal(0, await users.GetAccessFailedCountAsync(admin));
            Assert.Null(await users.GetLockoutEndDateAsync(admin));
            Assert.NotEqual(originalStamp, await users.GetSecurityStampAsync(admin));
        }
        using var revoked = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var newLogin = await Login(client, email, newPassword);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task Missing_or_non_admin_account_cannot_be_reset_or_promoted()
    {
        using var factory = fixture.CreateFactory();
        var email = Email();
        var password = Password();
        await CreateAccount(factory, email, password, Roles.Student);
        foreach (var target in new[] { email, Email() })
        {
            var command = await RunCommand(fixture.ConnectionString, target, Password());
            Assert.NotEqual(0, command.ExitCode);
            Assert.DoesNotContain(password, command.Output);
        }
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var student = (await users.FindByEmailAsync(email))!;
        Assert.True(await users.CheckPasswordAsync(student, password));
        Assert.False(await users.IsInRoleAsync(student, Roles.Admin));
    }

    [Fact]
    public async Task Weak_password_or_invalid_email_leaves_the_administrator_unchanged()
    {
        using var factory = fixture.CreateFactory();
        var email = Email();
        var password = Password();
        await CreateAccount(factory, email, password, Roles.Admin);
        string stamp;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            stamp = await users.GetSecurityStampAsync((await users.FindByEmailAsync(email))!);
        }
        var invalidPassword = await RunCommand(fixture.ConnectionString, email, "weak");
        var invalidEmail = await RunCommand(fixture.ConnectionString, "admin@invalid", Password());
        Assert.NotEqual(0, invalidPassword.ExitCode);
        Assert.NotEqual(0, invalidEmail.ExitCode);
        Assert.DoesNotContain("weak", invalidPassword.Output);

        using var verification = factory.Services.CreateScope();
        var manager = verification.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await manager.FindByEmailAsync(email))!;
        Assert.True(await manager.CheckPasswordAsync(admin, password));
        Assert.Equal(stamp, await manager.GetSecurityStampAsync(admin));
        Assert.True(await manager.IsInRoleAsync(admin, Roles.Admin));
    }
}
