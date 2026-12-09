using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;

namespace LectureFlow.Api.Services;

public class AdminPasswordReset(LectureFlowDbContext db, UserManager<ApplicationUser> users)
{
    public async Task RunAsync()
    {
        // This one-time command deliberately ignores User Secrets and appsettings.
        var email = Environment.GetEnvironmentVariable("ResetAdmin__Email")?.Trim();
        var newPassword = Environment.GetEnvironmentVariable("ResetAdmin__NewPassword");
        if (email is null || !DottedEmailAddressAttribute.IsValidEmail(email) ||
            string.IsNullOrEmpty(newPassword) || newPassword.Length > 256)
            throw new InvalidOperationException("Invalid administrator reset configuration.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        var admin = await users.FindByEmailAsync(email);
        if (admin is null || !await users.IsInRoleAsync(admin, Roles.Admin))
            throw new InvalidOperationException("Administrator reset target is unavailable.");

        // Keep the token inside this process; it is never returned or logged.
        var token = await users.GeneratePasswordResetTokenAsync(admin);
        var reset = await users.ResetPasswordAsync(admin, token, newPassword);
        if (!reset.Succeeded)
            throw new InvalidOperationException("Administrator password reset failed. Check the password policy.");

        if (!(await users.ResetAccessFailedCountAsync(admin)).Succeeded ||
            !(await users.SetLockoutEndDateAsync(admin, null)).Succeeded ||
            !(await users.UpdateSecurityStampAsync(admin)).Succeeded)
            throw new InvalidOperationException("Administrator password reset could not be completed.");

        await transaction.CommitAsync();
    }
}
