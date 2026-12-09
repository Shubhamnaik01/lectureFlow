using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class ProductionConfigurationTests(PostgresFixture database)
{
    private sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                return following();
            });
            next(app);
        };
    }

    private sealed class ConfiguredFactory(string connection, IPAddress? remoteAddress = null,
        string? keyDirectory = null, string? certificatePath = null, string? certificatePassword = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:LectureFlow", connection);
            if (remoteAddress is not null)
            {
                builder.UseSetting("ReverseProxy:KnownProxies:0", "192.0.2.10");
                builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(
                    new RemoteAddressFilter(remoteAddress)));
            }
            if (keyDirectory is not null)
            {
                builder.UseSetting("DataProtection:KeyDirectory", keyDirectory);
                builder.UseSetting("DataProtection:CertificatePath", certificatePath);
                builder.UseSetting("DataProtection:CertificatePassword", certificatePassword);
            }
        }
    }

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
