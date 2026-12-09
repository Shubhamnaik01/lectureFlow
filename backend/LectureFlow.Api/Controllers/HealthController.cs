using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LectureFlow.Api.Controllers;

[ApiController]
[Route("health/live")]
public class HealthController : ControllerBase
{
    // Process liveness only. Database connectivity is deliberately not checked here.
    [HttpGet, AllowAnonymous]
    public IActionResult Live() => Ok();
}
