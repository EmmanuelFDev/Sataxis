using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/responsibles")]
[Authorize]
[ResourcePermission(PersonPermissions.Read)]
[ResourcePermission(PositionPermissions.Read)]
[ResourcePermission(TechnicalPlatformPermissions.Read)]
[ResourcePermission(BusinessApplicationPermissions.Read)]
public sealed class ResponsiblesController : ControllerBase
{
    private readonly IResponsibleManagementService _responsibles;
    public ResponsiblesController(
        IResponsibleManagementService responsibles
    )
    {
        _responsibles = responsibles;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ResponsibleRow>>> List(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _responsibles.GetAllAsync(cancellationToken));
    }

}
