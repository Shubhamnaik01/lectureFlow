using System.ComponentModel.DataAnnotations;
using System.Data;
using LectureFlow.Api.Data;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LectureFlow.Api.Services;

public class AdminProvisioning(LectureFlowDbContext db, UserManager<ApplicationUser> users, IConfiguration config)
{
    public async Task RunAsync()
    {
        var email = config["BootstrapAdmin:Email"]?.Trim();
        var password = config["BootstrapAdmin:Password"];
        if (string.IsNullOrEmpty(email) || email.Length > 256 || !new EmailAddressAttribute().IsValid(email)
            || string.IsNullOrEmpty(password) || password.Length > 256)
            throw new InvalidOperationException("Supply a valid BootstrapAdmin email and password.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        // Serialize concurrent bootstrap commands within this database.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(671825901)");
        if ((await users.GetUsersInRoleAsync(Roles.Admin)).Count > 0)
            return;

        if (await users.FindByEmailAsync(email) is not null)
            throw new InvalidOperationException("Bootstrap requires a new account.");

        var admin = new ApplicationUser { Name = "Administrator", Email = email, UserName = email };
        var created = await users.CreateAsync(admin, password);
        if (!created.Succeeded)
            throw new InvalidOperationException("Administrator creation failed. Check the email and password policy.");
        if (!(await users.AddToRoleAsync(admin, Roles.Admin)).Succeeded)
            throw new InvalidOperationException("Administrator role assignment failed.");

        await transaction.CommitAsync();
    }
}
