using System.Security.Claims;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;

namespace LectureFlow.Api.Services;

public class AuthService(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
{
    public async Task<CurrentUserResponse?> LoginAsync(LoginRequest request)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
            return null;

        var result = await signIn.PasswordSignInAsync(user, request.Password, isPersistent: false, lockoutOnFailure: true);
        return result.Succeeded ? await DescribeAsync(user) : null;
    }

    public async Task<CurrentUserResponse?> CurrentAsync(ClaimsPrincipal principal)
    {
        var user = await users.GetUserAsync(principal);
        return user is { IsActive: true } ? await DescribeAsync(user) : null;
    }

    public Task LogoutAsync() => signIn.SignOutAsync();

    private async Task<CurrentUserResponse> DescribeAsync(ApplicationUser user) =>
        new(user.Id, user.Name, user.Email!, await users.GetRolesAsync(user), user.MustChangePassword);
}
