using Microsoft.AspNetCore.Identity;

namespace LectureFlow.Api.Models;

public class ApplicationUser : IdentityUser<Guid>
{
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Professor = "Professor";
    public const string Student = "Student";
}
