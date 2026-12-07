using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LectureFlow.Api.Controllers;

[ApiController]
[Route("api/workspaces")]
public class WorkspacesController : ControllerBase
{
    [HttpGet("admin"), Authorize(Roles = Roles.Admin)]
    public WorkspaceResponse Admin() => new(Roles.Admin);

    [HttpGet("professor"), Authorize(Roles = Roles.Professor)]
    public WorkspaceResponse Professor() => new(Roles.Professor);

    [HttpGet("student"), Authorize(Roles = Roles.Student)]
    public WorkspaceResponse Student() => new(Roles.Student);
}
