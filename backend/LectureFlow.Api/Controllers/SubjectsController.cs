using System.Security.Claims;
using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LectureFlow.Api.Controllers;

[ApiController, Authorize(Roles = Roles.Professor)]
[Route("api/professor/subjects")]
public class SubjectsController(LectureFlowDbContext db) : ControllerBase
{
    private async Task<int?> OwnId() => await db.Professors.Where(p => p.UserId ==
        Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!)).Select(p => (int?)p.Id).SingleOrDefaultAsync();

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var id = await OwnId();
        return id is null ? NotFound() : Ok(await db.Subjects.AsNoTracking().Where(s => s.ProfessorId == id)
            .OrderBy(s => s.Name).Select(s => new SubjectResponse(s.Id, s.ProfessorId, s.Name)).ToListAsync());
    }
    [HttpPost]
    public async Task<IActionResult> Create(SubjectInput input)
    {
        if (!ResourceService.Valid(input.Name)) return BadRequest("Name is required.");
        var id = await OwnId();
        if (id is null) return NotFound();
        var subject = new Subject { ProfessorId = id.Value, Name = input.Name.Trim() };
        db.Subjects.Add(subject);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ResourceService.Duplicate(ex)) { return Conflict("Subject name already exists."); }
        return Created($"/api/professor/subjects/{subject.Id}", new SubjectResponse(subject.Id, id.Value, subject.Name));
    }
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, SubjectInput input)
    {
        if (!ResourceService.Valid(input.Name)) return BadRequest("Name is required.");
        var owner = await OwnId();
        var subject = await db.Subjects.SingleOrDefaultAsync(s => s.Id == id && s.ProfessorId == owner);
        if (subject is null) return NotFound();
        subject.Name = input.Name.Trim();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ResourceService.Duplicate(ex)) { return Conflict("Subject name already exists."); }
        return Ok(new SubjectResponse(subject.Id, subject.ProfessorId, subject.Name));
    }
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var owner = await OwnId();
        var subject = await db.Subjects.SingleOrDefaultAsync(s => s.Id == id && s.ProfessorId == owner);
        if (subject is null) return NotFound();
        if (await db.Lectures.AnyAsync(l => l.SubjectId == id)) return Conflict("Subject is referenced by lectures.");
        db.Subjects.Remove(subject);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict("Subject is referenced by lectures."); }
        return NoContent();
    }
}