using System.Security.Claims;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LectureFlow.Api.Controllers;

[ApiController]
public class TimetablesController(TimetableService timetables) : ControllerBase
{
    [HttpGet("api/admin/timetable"), Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<List<TimetableEntry>>> Institution(
        int? professorId, int? batchId, int? subjectId, DayOfWeek? dayOfWeek)
    {
        if (dayOfWeek.HasValue && !Enum.IsDefined(dayOfWeek.Value))
            return BadRequest();
        return await timetables.ReadAsync(professorId, batchId, subjectId, dayOfWeek);
    }

    [HttpGet("api/professor/timetable"), Authorize(Roles = Roles.Professor)]
    public async Task<ActionResult<List<TimetableEntry>>> Professor()
    {
        var id = await timetables.ProfessorIdAsync(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
        if (id is null) return NotFound();
        return await timetables.ReadAsync(professorId: id);
    }

    [HttpGet("api/student/timetable"), Authorize(Roles = Roles.Student)]
    public async Task<ActionResult<List<TimetableEntry>>> Student()
    {
        var batchId = await timetables.StudentBatchAsync(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
        if (batchId is null) return NotFound();
        return await timetables.ReadAsync(batchId: batchId);
    }

    [HttpGet("api/student/profile"), Authorize(Roles = Roles.Student)]
    public async Task<ActionResult<StudentProfileResponse>> StudentProfile()
    {
        var profile = await timetables.StudentProfileAsync(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));
        return profile is null ? NotFound() : profile;
    }
}
