using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace LectureFlow.Api.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record BatchInput([Required, MaxLength(100)] string Name, [MaxLength(500)] string? Description);
public record StatusInput([Required] bool? IsActive);
public record BatchResponse(int Id, string Name, string? Description, bool IsActive);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record AccountInput([Required, MaxLength(120)] string Name, [Required, DottedEmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record StudentInput([Required, MaxLength(120)] string Name, [Required, DottedEmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password, [Range(1, int.MaxValue)] int BatchId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record AccountUpdate([Required, MaxLength(120)] string Name, [Required, DottedEmailAddress, MaxLength(256)] string Email);
public record BatchAssignment([Range(1, int.MaxValue)] int BatchId);
public record ProfessorResponse(int Id, string Name, string Email, bool IsActive);
public record StudentResponse(int Id, string Name, string Email, bool IsActive, int BatchId);
public record SubjectResponse(int Id, int ProfessorId, string Name);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SubjectInput([Required, MaxLength(150)] string Name);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record LectureInput([Range(1, int.MaxValue)] int ProfessorId, [Range(1, int.MaxValue)] int SubjectId,
    [Range(1, int.MaxValue)] int BatchId, DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime);
public record LectureResponse(int Id, int ProfessorId, int SubjectId, int BatchId, DayOfWeek DayOfWeek,
    TimeOnly StartTime, TimeOnly EndTime, string Status);
public record ScheduleConflict(string Type, int ExistingLectureId, string ResourceName, DayOfWeek DayOfWeek,
    TimeOnly StartTime, TimeOnly EndTime, string Explanation);
public record ChangePasswordInput([Required, MaxLength(256)] string CurrentPassword, [Required, MaxLength(256)] string NewPassword);
