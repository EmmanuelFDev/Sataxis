using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/modelapprovalpreview")]
[Authorize]
public sealed class CatalogApprovalPreviewController(IGovernancePolicyModelService policies, ICurrentSysUserService requester,
    IResourcePermissionEvaluator permissions) : ControllerBase
{
    [HttpPost]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<IActionResult> Preview([FromBody] CatalogApprovalPreviewRequest request, CancellationToken ct)
    {
        if (requester.SysUserPublicId is not Guid userId || UnavailableModelResources.Contains(request.EntityType)) return Forbid();
        var read = ResourcePermissionCatalog.Key(request.EntityType, "Read");
        if (ResourcePermissionCatalog.IsAssignable(read))
        {
            var scope = ModelBusinessActionCatalog.Find(request.EntityType, request.Operation);
            if (scope is null) return BadRequest(new { error = "La operación no admite una vista previa de catálogo." });
            await permissions.RequireAsync([read, ResourcePermissionCatalog.Key(scope.PolicyEntityType, scope.PolicyOperationType)], ct);
        }
        else await permissions.RequireAsync([ActionGovernancePolicyPermissions.Read], ct);
        var response = await policies.PreviewCatalogApprovalAsync(request, userId, ct);
        return response.Status switch
        {
            UseCaseHttpStatus.Ok => Ok(response.Value),
            UseCaseHttpStatus.NotFound => NotFound(response.Value),
            UseCaseHttpStatus.Conflict => Conflict(response.Value),
            UseCaseHttpStatus.Forbidden => Forbid(),
            _ => BadRequest(response.Value)
        };
    }
}
