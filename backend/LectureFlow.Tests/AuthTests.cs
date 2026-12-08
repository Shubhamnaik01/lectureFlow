using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class AuthTests(PostgresFixture database) : IDisposable
{
    private readonly WebApplicationFactory<Program> factory = database.CreateFactory();
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private async Task<LoginRequest> Account(string role)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a9!";
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Name = "Test account", UserName = email, Email = email };
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return new LoginRequest(email, password);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string route, object? data = null)
    {
        var token = await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/" + route);
        request.Headers.Add("X-CSRF-TOKEN", token!.RequestToken);
        if (data is not null) request.Content = JsonContent.Create(data);
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData(Roles.Admin, "student")]
    [InlineData(Roles.Professor, "admin")]
    [InlineData(Roles.Student, "professor")]
    public async Task Session_enforces_roles_and_returns_only_public_fields(string role, string forbidden)
    {
        using var client = Client();
        var account = await Account(role);
        var login = await Post(client, "login", account);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), value => value.StartsWith("LectureFlow.Session="));
        Assert.Contains("httponly", cookie.ToLowerInvariant());
        Assert.Contains("secure", cookie.ToLowerInvariant());
        Assert.Contains("samesite=lax", cookie.ToLowerInvariant());
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(new[] { "email", "id", "mustChangePassword", "name", "roles" }, me.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(account.Email, me.GetProperty("email").GetString());
        Assert.Equal(role, me.GetProperty("roles")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/workspaces/" + role.ToLowerInvariant())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/workspaces/" + forbidden)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, "logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/me")]
    [InlineData("/api/workspaces/admin")]
    [InlineData("/api/workspaces/student")]
    public async Task Anonymous_access_returns_401(string path)
    {
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Invalid_input_and_client_supplied_role_are_rejected()
    {
        using var client = Client();
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "login", new { email = "bad", password = "" })).StatusCode);
        var account = await Account(Roles.Student);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, "login", new { account.Email, account.Password, role = "Admin" })).StatusCode);
    }

    [Fact]
    public async Task Repeated_wrong_password_locks_account_and_unknown_user_has_same_response()
    {
        using var client = Client();
        var account = await Account(Roles.Student);
        var unknown = await Post(client, "login", account with { Email = "absent@example.test" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        for (int i = 0; i < 5; i++)
            Assert.Equal(unknown.StatusCode, (await Post(client, "login", account with { Password = "incorrect" })).StatusCode);
        Assert.Equal(unknown.StatusCode, (await Post(client, "login", account)).StatusCode);
    }

    [Fact]
    public async Task Rate_limit_returns_429()
    {
        using var client = Client();
        var input = new { email = "absent@example.test", password = "incorrect" };
        for (int i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", input)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "login", input)).StatusCode);
    }

    [Fact]
    public async Task Both_writes_require_csrf_and_anonymous_token_cannot_be_reused_after_login()
    {
        using var client = Client();
        var account = await Account(Roles.Professor);
        var oldToken = await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/login", account)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "login", account)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        request.Headers.Add("X-CSRF-TOKEN", oldToken!.RequestToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Deactivation_revokes_existing_session_and_future_logins()
    {
        using var client = Client();
        var account = await Account(Roles.Professor);
        Assert.Equal(HttpStatusCode.OK, (await Post(client, "login", account)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(account.Email))!;
        user.IsActive = false;
        Assert.True((await users.UpdateAsync(user)).Succeeded);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/workspaces/professor")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(client, "login", account)).StatusCode);
    }

    public void Dispose() => factory.Dispose();
}
