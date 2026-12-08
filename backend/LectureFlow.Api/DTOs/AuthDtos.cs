using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LectureFlow.Api.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record LoginRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password);

public record CurrentUserResponse(Guid Id, string Name, string Email, IList<string> Roles, bool MustChangePassword);
public record AntiforgeryResponse(string RequestToken);
public record WorkspaceResponse(string Role);
