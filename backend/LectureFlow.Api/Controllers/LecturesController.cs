using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using LectureFlow.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LectureFlow.Api.Controllers;

[ApiController, Authorize(Roles = Roles.Admin)]
[Route("api/admin/lectures")]
public class LecturesController(LectureService lectures) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(bool cancelled = false) => Ok(await lectures.List(cancelled));
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id) => await lectures.Get(id) is { } item ? Ok(item) : NotFound();

    [HttpPost]
    public async Task<IActionResult> Create(LectureInput input)
    {
        var (item, error, conflicts) = await lectures.Save(input);
        if (conflicts is not null) return Conflict(new { conflicts });
        if (error is not null) return BadRequest(error);
        return CreatedAtAction(nameof(Get), new { id = item!.Id }, item);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, LectureInput input)
    {
        var (item, error, conflicts) = await lectures.Save(input, id);
        if (conflicts is not null) return Conflict(new { conflicts });
        if (error == "Missing") return NotFound();
        if (error == "Cancelled lectures cannot be edited.") return Conflict(error);
        if (error is not null) return BadRequest(error);
        return Ok(item);
    }

    [HttpPatch("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id) =>
        await lectures.Cancel(id) switch
        {
            null => NotFound(), false => Conflict("Lecture is already cancelled."), true => NoContent()
        };
}