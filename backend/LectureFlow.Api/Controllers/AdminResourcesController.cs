using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LectureFlow.Api.Controllers;

[ApiController, Authorize(Roles = Roles.Admin)]
[Route("api/admin")]
public class AdminResourcesController(ResourceService resources) : ControllerBase
{
    private static bool Invalid(string? value) => !ResourceService.Valid(value);
    private static bool Duplicate(DbUpdateException ex) => ResourceService.Duplicate(ex);

    [HttpGet("batches")]
    public async Task<IActionResult> Batches() => Ok(await resources.Batches());
    [HttpGet("batches/{id:int}")]
    public async Task<IActionResult> Batch(int id) => await resources.Batch(id) is { } item ? Ok(item) : NotFound();
    [HttpPost("batches")]
    public async Task<IActionResult> CreateBatch(BatchInput input)
    {
        if (Invalid(input.Name)) return BadRequest("Batch name is required.");
        try
        {
            var item = await resources.CreateBatch(input);
            return CreatedAtAction(nameof(Batch), new { id = item.Id }, item);
        }
        catch (DbUpdateException ex) when (Duplicate(ex)) { return Conflict("Batch name already exists."); }
    }
    [HttpPut("batches/{id:int}")]
    public async Task<IActionResult> UpdateBatch(int id, BatchInput input)
    {
        if (Invalid(input.Name)) return BadRequest("Batch name is required.");
        try { return await resources.UpdateBatch(id, input) is { } item ? Ok(item) : NotFound(); }
        catch (DbUpdateException ex) when (Duplicate(ex)) { return Conflict("Batch name already exists."); }
    }
    [HttpPatch("batches/{id:int}/status")]
    public async Task<IActionResult> BatchStatus(int id, StatusInput input) =>
        await resources.SetBatchStatus(id, input.IsActive!.Value) switch
        {
            null => NotFound(), false => Conflict("Resolve active students and lectures first."), true => NoContent()
        };
    [HttpGet("batches/{id:int}/students")]
    public async Task<IActionResult> BatchStudents(int id) =>
        await resources.Batch(id) is null ? NotFound() : Ok(await resources.BatchStudents(id));

    [HttpGet("professors")]
    public async Task<IActionResult> Professors() => Ok(await resources.Professors());
    [HttpGet("professors/{id:int}")]
    public async Task<IActionResult> Professor(int id) => await resources.Professor(id) is { } item ? Ok(item) : NotFound();
    [HttpPost("professors")]
    public async Task<IActionResult> CreateProfessor(AccountInput input)
    {
        if (Invalid(input.Name)) return BadRequest("Name is required.");
        var (id, error) = await resources.CreateAccount(input, Roles.Professor);
        if (error is not null) return error.Contains("exists") ? Conflict(error) : BadRequest(error);
        return CreatedAtAction(nameof(Professor), new { id }, await resources.Professor(id!.Value));
    }
    [HttpPut("professors/{id:int}")]
    public async Task<IActionResult> UpdateProfessor(int id, AccountUpdate input)
    {
        if (Invalid(input.Name)) return BadRequest("Name is required.");
        var error = await resources.UpdateAccount(id, Roles.Professor, input);
        if (error == "Missing") return NotFound();
        if (error is not null) return Conflict(error);
        return await resources.Professor(id) is { } item ? Ok(item) : NotFound();
    }
    [HttpPatch("professors/{id:int}/status")]
    public async Task<IActionResult> ProfessorStatus(int id, StatusInput input) =>
        await resources.SetAccountStatus(id, Roles.Professor, input.IsActive!.Value) switch
        {
            null => NotFound(), false => Conflict("Resolve active lectures first."), true => NoContent()
        };
    [HttpGet("professors/{id:int}/subjects")]
    public async Task<IActionResult> ProfessorSubjects(int id) =>
        await resources.Professor(id) is null ? NotFound() : Ok(await resources.ProfessorSubjects(id));
    [HttpDelete("professors/{id:int}")]
    public async Task<IActionResult> DeleteProfessor(int id) =>
        await resources.DeleteAccount(id, Roles.Professor) switch
        {
            null => NoContent(), "Missing" => NotFound(), var error => Conflict(error)
        };

    [HttpGet("students")]
    public async Task<IActionResult> Students() => Ok(await resources.Students());
    [HttpGet("students/{id:int}")]
    public async Task<IActionResult> Student(int id) => await resources.Student(id) is { } item ? Ok(item) : NotFound();
    [HttpPost("students")]
    public async Task<IActionResult> CreateStudent(StudentInput input)
    {
        if (Invalid(input.Name)) return BadRequest("Name is required.");
        var (id, error) = await resources.CreateAccount(
            new AccountInput(input.Name, input.Email, input.Password), Roles.Student, input.BatchId);
        if (error is not null) return error.Contains("exists") ? Conflict(error) : BadRequest(error);
        return CreatedAtAction(nameof(Student), new { id }, await resources.Student(id!.Value));
    }
    [HttpPut("students/{id:int}")]
    public async Task<IActionResult> UpdateStudent(int id, AccountUpdate input)
    {
        if (Invalid(input.Name)) return BadRequest("Name is required.");
        var error = await resources.UpdateAccount(id, Roles.Student, input);
        if (error == "Missing") return NotFound();
        if (error is not null) return Conflict(error);
        return await resources.Student(id) is { } item ? Ok(item) : NotFound();
    }
    [HttpPatch("students/{id:int}/status")]
    public async Task<IActionResult> StudentStatus(int id, StatusInput input) =>
        await resources.SetAccountStatus(id, Roles.Student, input.IsActive!.Value) switch
        {
            null => NotFound(), true => NoContent(), _ => Conflict()
        };
    [HttpPatch("students/{id:int}/batch")]
    public async Task<IActionResult> Transfer(int id, BatchAssignment input)
    {
        var error = await resources.Transfer(id, input.BatchId);
        if (error == "Missing") return NotFound();
        if (error is not null) return BadRequest(error);
        return await resources.Student(id) is { } item ? Ok(item) : NotFound();
    }
    [HttpDelete("students/{id:int}")]
    public async Task<IActionResult> DeleteStudent(int id) =>
        await resources.DeleteAccount(id, Roles.Student) switch
        {
            null => NoContent(), "Missing" => NotFound(), var error => Conflict(error)
        };
}
