using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(ActionGovernancePolicyPermissions.Read, AccessGovernancePolicyPermissions.Read)]
[Route("api/approval-responsibilities")]
public sealed class ApprovalResponsibilitiesController : ControllerBase
{
    [HttpGet("options")]
    public ActionResult<IReadOnlyList<ApprovalResponsibilityOption>> GetOptions(
        [FromQuery] string entityType, [FromQuery] string[] operations, [FromQuery] string? structureType)
    {
        if (operations.Length is 0 or > 260 || (structureType is not null && !ApprovalResponsibilityCatalog.StructureTypes.Contains(structureType))
            || (entityType == "Access" ? operations.Any(operation => operation is not ("Grant" or "Revoke"))
                : operations.Any(operation => ModelBusinessActionCatalog.Find(entityType, operation) is null)))
            return BadRequest(new { error = "La entidad, las operaciones o la estructura del flujo no son válidas." });
        return Ok(ApprovalResponsibilityCatalog.Options(entityType, operations, structureType));
    }
}
