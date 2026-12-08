using LectureFlow.Api.DTOs;
using LectureFlow.Api.Data;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LectureFlow.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(AuthService auth) : ControllerBase
{
    [HttpGet("csrf"), AllowAnonymous]
    public AntiforgeryResponse Csrf([FromServices] IAntiforgery antiforgery) =>
        new(antiforgery.GetAndStoreTokens(HttpContext).RequestToken!);

    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("login")]
    public async Task<ActionResult<CurrentUserResponse>> Login(LoginRequest request)
    {
        var user = await auth.LoginAsync(request);
        return user is null ? Unauthorized() : Ok(user);
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me()
    {
        var user = await auth.CurrentAsync(User);
        return user is null ? Unauthorized() : Ok(user);
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordInput input,
        [FromServices] UserManager<ApplicationUser> users, [FromServices] SignInManager<ApplicationUser> signIn,
        [FromServices] LectureFlowDbContext db)
    {
        if (input.CurrentPassword == input.NewPassword)
            return BadRequest("Choose a different new password.");
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        if (!result.Succeeded) return BadRequest("Password change failed. Check current and new passwords.");
        user.MustChangePassword = false;
        if (!(await users.UpdateAsync(user)).Succeeded)
            return Conflict("Password change could not be completed. Try again.");
        await transaction.CommitAsync();
        await signIn.SignOutAsync();
        return NoContent();
    }
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await auth.LogoutAsync();
        return NoContent();
    }
}
