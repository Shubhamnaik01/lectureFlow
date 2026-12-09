using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class ProductionConfigurationTests(PostgresFixture database)
{
    private sealed class RemoteAddressFilter(IPAddress address, Action<HttpContext>? observe = null) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                await following();
                observe?.Invoke(context);
            });
            next(app);
        };
    }

    private sealed class ConfiguredFactory(string connection, IPAddress? remoteAddress = null,
        string? keyDirectory = null, string? certificatePath = null, string? certificatePassword = null,
        bool useTrustedProxy = true, IReadOnlyDictionary<string, string>? additionalSettings = null,
        string? contentRoot = null, string environment = "Testing", Action<HttpContext>? observe = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:LectureFlow", connection);
            if (contentRoot is not null)
            {
                builder.UseContentRoot(contentRoot);
                builder.UseWebRoot("wwwroot");
            }
            if (additionalSettings is not null)
                foreach (var (key, value) in additionalSettings) builder.UseSetting(key, value);
            if (remoteAddress is not null)
            {
                if (useTrustedProxy) builder.UseSetting("ReverseProxy:KnownProxies:0", "192.0.2.10");
                builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(
                    new RemoteAddressFilter(remoteAddress, observe)));
            }
            if (keyDirectory is not null)
            {
                builder.UseSetting("DataProtection:KeyDirectory", keyDirectory);
                builder.UseSetting("DataProtection:CertificatePath", certificatePath);
                builder.UseSetting("DataProtection:CertificatePassword", certificatePassword);
            }
        }
    }

    private static Dictionary<string, string> RenderSettings(int? loginLimit = null) => new()
    {
        ["Hosting:RenderEdgeHttps"] = "true",
        ["RENDER"] = "true",
        ["RENDER_SERVICE_TYPE"] = "web",
        ["Hosting:RenderSharedLoginPermitLimit"] = (loginLimit ?? 10).ToString()
    };

    [Fact]
    public async Task Liveness_works_without_forwarded_headers_but_other_plain_http_requests_do_not()
    {
        using var factory = new ConfiguredFactory(database.ConnectionString, IPAddress.Parse("192.0.2.11"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(string.Empty, await live.Content.ReadAsStringAsync());

        using var api = await client.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.BadRequest, api.StatusCode);
        using var unsafeHealth = await client.PostAsync("/health/live", new StringContent(""));
        Assert.Equal(HttpStatusCode.BadRequest, unsafeHealth.StatusCode);
    }

    [Fact]
    public async Task Only_a_configured_proxy_can_supply_the_https_scheme()
    {
        using var trustedFactory = new ConfiguredFactory(database.ConnectionString, IPAddress.Parse("192.0.2.10"));
        using var trusted = trustedFactory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });
        using var trustedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        trustedRequest.Headers.Add("X-Forwarded-Proto", "https");
        trustedRequest.Headers.Add("X-Forwarded-For", "198.51.100.25");
        var accepted = await trusted.SendAsync(trustedRequest);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains(accepted.Headers.GetValues("Set-Cookie"), value =>
            value.Contains("LectureFlow.Antiforgery") && value.Contains("secure", StringComparison.OrdinalIgnoreCase));
        Assert.True(accepted.Headers.Contains("Strict-Transport-Security"));
        Assert.True(accepted.Headers.CacheControl?.NoStore);

        using var missingRequest = new HttpRequestMessage(HttpMethod.Get, "/api/does-not-exist");
        missingRequest.Headers.Add("X-Forwarded-Proto", "https");
        var missing = await trusted.SendAsync(missingRequest);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(missing.Headers.CacheControl?.NoStore);
        Assert.NotEqual("text/html", missing.Content.Headers.ContentType?.MediaType);

        using var untrustedFactory = new ConfiguredFactory(database.ConnectionString, IPAddress.Parse("192.0.2.11"));
        using var untrusted = untrustedFactory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });
        using var untrustedRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        untrustedRequest.Headers.Add("X-Forwarded-Proto", "https");
        untrustedRequest.Headers.Add("X-Forwarded-For", "198.51.100.25");
        var rejected = await untrusted.SendAsync(untrustedRequest);
        Assert.NotEqual(HttpStatusCode.OK, rejected.StatusCode);
    }

    [Fact]
    public async Task Login_rate_limit_uses_the_client_address_from_a_trusted_proxy()
    {
        using var factory = new ConfiguredFactory(database.ConnectionString, IPAddress.Parse("192.0.2.10"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });

        async Task<HttpResponseMessage> Attempt(string clientAddress)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("X-Forwarded-For", clientAddress);
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            return await client.SendAsync(request);
        }

        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var response = await Attempt("198.51.100.25");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var limited = await Attempt("198.51.100.25");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var otherClient = await Attempt("198.51.100.26");
        Assert.Equal(HttpStatusCode.BadRequest, otherClient.StatusCode);
    }

    [Fact]
    public async Task Render_mode_sets_https_without_accepting_caller_forwarding_headers()
    {
        IPAddress? observedAddress = null;
        using var factory = new ConfiguredFactory(database.ConnectionString,
            remoteAddress: IPAddress.Parse("192.0.2.11"), useTrustedProxy: false,
            additionalSettings: RenderSettings(), environment: "Production",
            observe: context => observedAddress = context.Connection.RemoteIpAddress);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });

        using var csrfRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        csrfRequest.Headers.Add("X-Forwarded-Proto", "http");
        csrfRequest.Headers.Add("X-Forwarded-For", "198.51.100.25");
        using var csrf = await client.SendAsync(csrfRequest);
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        Assert.Equal(IPAddress.Parse("192.0.2.11"), observedAddress);
        Assert.True(csrf.Headers.Contains("Strict-Transport-Security"));
        Assert.Contains(csrf.Headers.GetValues("Set-Cookie"), value =>
            value.Contains("LectureFlow.Antiforgery") &&
            value.Contains("secure", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("httponly", StringComparison.OrdinalIgnoreCase));
        var antiforgeryCookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("LectureFlow.Antiforgery=")).Split(';')[0];
        var token = (await csrf.Content.ReadFromJsonAsync<AntiforgeryResponse>())!.RequestToken;

        var email = $"{Guid.NewGuid():N}@example.test";
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a9!";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { Name = "Render test", UserName = email, Email = email };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, Roles.Admin)).Succeeded);
        }
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        loginRequest.Headers.Add("X-CSRF-TOKEN", token);
        loginRequest.Headers.Add("Cookie", antiforgeryCookie);
        loginRequest.Headers.Add("X-Forwarded-Proto", "http");
        loginRequest.Headers.Add("X-Forwarded-For", "203.0.113.50");
        loginRequest.Content = JsonContent.Create(new LoginRequest(email, password));
        using var login = await client.SendAsync(loginRequest);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(IPAddress.Parse("192.0.2.11"), observedAddress);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith("LectureFlow.Session=") &&
            value.Contains("secure", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Render_mode_shares_a_configurable_login_limit_without_trusting_client_ip_headers()
    {
        using var factory = new ConfiguredFactory(database.ConnectionString,
            remoteAddress: IPAddress.Parse("192.0.2.11"), useTrustedProxy: false,
            additionalSettings: RenderSettings(loginLimit: 2), environment: "Production");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });

        async Task<HttpResponseMessage> Attempt(string claimedAddress)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("X-Forwarded-For", claimedAddress);
            request.Content = JsonContent.Create(new { });
            return await client.SendAsync(request);
        }

        using var first = await Attempt("198.51.100.25");
        using var second = await Attempt("203.0.113.50");
        using var limited = await Attempt("192.0.2.99");
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Password_change_deep_link_and_assets_remain_available_while_academic_api_is_blocked()
    {
        var root = Directory.CreateTempSubdirectory("lectureflow-spa-test-");
        try
        {
            var webRoot = Directory.CreateDirectory(Path.Combine(root.FullName, "wwwroot"));
            Directory.CreateDirectory(Path.Combine(webRoot.FullName, "assets"));
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<html>LectureFlow test shell</html>");
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "assets", "app.css"), "body { color: navy; }");
            using var factory = new ConfiguredFactory(database.ConnectionString,
                additionalSettings: RenderSettings(), contentRoot: root.FullName, environment: "Production");
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
                { BaseAddress = new Uri("http://lectureflow.test"), AllowAutoRedirect = false });

            var email = $"{Guid.NewGuid():N}@example.test";
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "a9!";
            using (var scope = factory.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser
                    { Name = "Initial password test", UserName = email, Email = email, MustChangePassword = true };
                Assert.True((await users.CreateAsync(user, password)).Succeeded);
                Assert.True((await users.AddToRoleAsync(user, Roles.Admin)).Succeeded);
            }
            using var csrf = await client.GetAsync("/api/auth/csrf");
            var token = (await csrf.Content.ReadFromJsonAsync<AntiforgeryResponse>())!.RequestToken;
            var antiforgeryCookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie"),
                value => value.StartsWith("LectureFlow.Antiforgery=")).Split(';')[0];
            using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            loginRequest.Headers.Add("X-CSRF-TOKEN", token);
            loginRequest.Headers.Add("Cookie", antiforgeryCookie);
            loginRequest.Content = JsonContent.Create(new LoginRequest(email, password));
            using var login = await client.SendAsync(loginRequest);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            var sessionCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"),
                value => value.StartsWith("LectureFlow.Session=")).Split(';')[0];

            async Task<HttpResponseMessage> AuthenticatedGet(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Add("Cookie", sessionCookie);
                return await client.SendAsync(request);
            }

            using var deepLink = await AuthenticatedGet("/change-password");
            Assert.Equal(HttpStatusCode.OK, deepLink.StatusCode);
            Assert.Contains("LectureFlow test shell", await deepLink.Content.ReadAsStringAsync());
            using var asset = await AuthenticatedGet("/assets/app.css");
            Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
            using var academicApi = await AuthenticatedGet("/api/workspaces/admin");
            Assert.Equal(HttpStatusCode.Forbidden, academicApi.StatusCode);
            using var unknownApi = await AuthenticatedGet("/api/not-a-route");
            Assert.Equal(HttpStatusCode.NotFound, unknownApi.StatusCode);
            Assert.NotEqual("text/html", unknownApi.Content.Headers.ContentType?.MediaType);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void Render_mode_rejects_ambiguous_or_unsupported_hosting_settings()
    {
        var cases = new List<(Dictionary<string, string> Settings, string Environment, bool TrustedProxy)>();
        var missingRender = RenderSettings(); missingRender.Remove("RENDER");
        cases.Add((missingRender, "Production", false));
        var privateService = RenderSettings(); privateService["RENDER_SERVICE_TYPE"] = "pserv";
        cases.Add((privateService, "Production", false));
        cases.Add((RenderSettings(), "Development", false));
        cases.Add((RenderSettings(), "Production", true));
        var unrestrictedForwarding = RenderSettings(); unrestrictedForwarding["FORWARDEDHEADERS_ENABLED"] = "true";
        cases.Add((unrestrictedForwarding, "Production", false));
        var invalidLimit = RenderSettings(); invalidLimit["Hosting:RenderSharedLoginPermitLimit"] = "0";
        cases.Add((invalidLimit, "Production", false));
        cases.Add((new Dictionary<string, string> { ["Hosting:RenderEdgeHttps"] = "maybe" }, "Production", false));
        cases.Add((new Dictionary<string, string> { ["Hosting:RenderSharedLoginPermitLimit"] = "2" }, "Production", false));

        foreach (var (settings, environment, trustedProxy) in cases)
        {
            using var factory = new ConfiguredFactory(database.ConnectionString,
                remoteAddress: trustedProxy ? IPAddress.Parse("192.0.2.10") : null,
                additionalSettings: settings, environment: environment);
            Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        }
    }

    [Fact]
    public void Configured_key_ring_survives_an_application_restart()
    {
        var directory = Directory.CreateTempSubdirectory("lectureflow-dp-test-");
        try
        {
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var certificatePath = Path.Combine(directory.FullName, "keys.pfx");
            using (var rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=LectureFlow tests", rsa,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddDays(1));
                File.WriteAllBytes(certificatePath, certificate.Export(X509ContentType.Pfx, password));
            }
            var keyDirectory = Path.Combine(directory.FullName, "keys");
            Directory.CreateDirectory(keyDirectory);
            string protectedValue;
            using (var first = new ConfiguredFactory(database.ConnectionString, keyDirectory: keyDirectory,
                certificatePath: certificatePath, certificatePassword: password))
            {
                var protector = first.Services.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("Round4A key persistence test");
                protectedValue = protector.Protect("session payload");
            }
            using (var second = new ConfiguredFactory(database.ConnectionString, keyDirectory: keyDirectory,
                certificatePath: certificatePath, certificatePassword: password))
            {
                var protector = second.Services.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("Round4A key persistence test");
                Assert.Equal("session payload", protector.Unprotect(protectedValue));
            }
        }
        finally { directory.Delete(recursive: true); }
    }
}
