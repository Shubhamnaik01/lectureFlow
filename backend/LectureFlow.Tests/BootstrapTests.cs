using System.Security.Cryptography;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

// Bootstrap needs a database with no administrators, independent of the HTTP tests.
public class BootstrapTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    [Theory]
    [InlineData("paras@nvn")]
    [InlineData("admin@example..edu")]
    public async Task Bootstrap_rejects_email_without_a_valid_dotted_domain(string email)
    {
        using var factory = fixture.CreateFactory();
        using var scope = factory.Services.CreateScope();
        var config = new ConfigurationManager();
        config["BootstrapAdmin:Email"] = email;
        config["BootstrapAdmin:Password"] = "StrongBootstrapPassword9!";
        var provisioning = ActivatorUtilities.CreateInstance<AdminProvisioning>(scope.ServiceProvider, config);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provisioning.RunAsync());
    }

    [Fact]
    public async Task Bootstrap_refuses_existing_account_then_creates_only_one_administrator()
    {
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) + "a9!";
        const string occupied = "student@example.test";
        const string email = "admin@example.test";
        using var factory = fixture.CreateFactory();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var config = new ConfigurationManager();
        config["BootstrapAdmin:Email"] = occupied;
        config["BootstrapAdmin:Password"] = password;
        var provisioning = ActivatorUtilities.CreateInstance<AdminProvisioning>(scope.ServiceProvider, config);
        var existing = new ApplicationUser { Name = "Existing user", Email = occupied, UserName = occupied };
        Assert.True((await users.CreateAsync(existing, password)).Succeeded);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provisioning.RunAsync());
        Assert.False(await users.IsInRoleAsync(existing, Roles.Admin));

        config["BootstrapAdmin:Email"] = email;
        await provisioning.RunAsync();
        config["BootstrapAdmin:Email"] = "second@example.test";
        await provisioning.RunAsync();
        var admin = Assert.Single(await users.GetUsersInRoleAsync(Roles.Admin));
        Assert.Equal(email, admin.Email);
        Assert.True(await users.CheckPasswordAsync(admin, password));
    }
}
