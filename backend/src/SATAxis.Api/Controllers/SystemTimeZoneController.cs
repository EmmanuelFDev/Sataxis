using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Configuration;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/systemTimeZone")]
[Authorize]
public sealed class SystemTimeZoneController : ControllerBase
{
    private readonly ISystemTimeZoneProvider _systemTimeZone;

    public SystemTimeZoneController(
        ISystemTimeZoneProvider systemTimeZone
    )
    {
        _systemTimeZone = systemTimeZone;
    }

    [HttpGet]
    public async Task<ActionResult<SystemTimeZoneDescriptor>> Get(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _systemTimeZone.GetDescriptorAsync(cancellationToken));
    }
}
