using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(PersonPermissions.Read)]
[Route("api/organizationtree/personprofile")]
public sealed class OrganizationTreePersonProfileController : ControllerBase
{
    private readonly IPersonProfileApplicationService _profiles;
    public OrganizationTreePersonProfileController(
        IPersonProfileApplicationService profiles
    )
    {
        _profiles = profiles;
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _profiles.GetAsync(id, null, null, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] Guid? id,
        [FromQuery] string? email,
        [FromQuery] string? employeeNumber,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _profiles.GetAsync(id, email, employeeNumber, cancellationToken));
    }

    [HttpPut("{id}")]
    [ResourcePermission(PersonPermissions.UpdateAttributes, PersonPermissions.Activate, PersonPermissions.Deactivate)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] PutPersonProfileRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _profiles.UpdateAsync(id, request.ToValues(), cancellationToken));
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
