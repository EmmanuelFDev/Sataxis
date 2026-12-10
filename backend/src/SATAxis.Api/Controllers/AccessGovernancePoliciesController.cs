using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessgovernancepolicies")]
[ResourcePermission(AccessGovernancePolicyPermissions.Read)]
public sealed class AccessGovernancePoliciesController : DynamicPublicDtoCrudController<AccessGovernancePolicy, AccessGovernancePolicyResponse, SaveAccessGovernancePolicyRequest, AccessGovernancePolicyDynamicQueryDto>
{
    private readonly IAccessGovernancePolicyService _policies;
    private readonly IAccessCatalogPublicBoundaryService _publicBoundary;
    private readonly IGovernancePolicyModelService? _policyModel;
    private IGovernancePolicyModelService PolicyModel => _policyModel
        ?? throw new InvalidOperationException("No está disponible el gobierno de políticas.");

    public AccessGovernancePoliciesController(
        ICrudService<AccessGovernancePolicy> crud,
        IDynamicEntityQueryService<AccessGovernancePolicy> dynamicQueries,
        IAccessGovernancePolicyService policies,
        IAccessCatalogPublicBoundaryService publicBoundary,
        IGovernancePolicyModelService? policyModel = null
    ) : base(crud, dynamicQueries)
    {
        _policies = policies;
        _publicBoundary = publicBoundary;
        _policyModel = policyModel;
    }

    protected override Task<OperationResult<AccessGovernancePolicy>> ResolveAsync(
        SaveAccessGovernancePolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<AccessGovernancePolicyResponse> ToResponseAsync(
        AccessGovernancePolicy entity,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<AccessGovernancePolicyResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessGovernancePolicy> entities,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpPost]
    [ResourcePermission(AccessGovernancePolicyPermissions.Create)]
    public override async Task<ActionResult<AccessGovernancePolicyResponse>> Create(
        [FromBody] SaveAccessGovernancePolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await PolicyModel.CreateAccessAsync(request, cancellationToken);
        return result.Status == UseCaseHttpStatus.Ok && result.Value is AccessGovernancePolicyResponse policy
            ? CreatedAtAction(nameof(Get), new { id = policy.Id }, policy) : StatusCode((int)result.Status, result.Value);
    }

    [NonAction]
    public override Task<ActionResult<AccessGovernancePolicyResponse>> Update(Guid id, SaveAccessGovernancePolicyRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT de la política.");

    [NonAction]
    public override Task<ActionResult<AccessGovernancePolicyResponse>> UpdateViaPost(Guid id, SaveAccessGovernancePolicyRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT de la política.");

    [HttpGet("{id}/structure-locks")]
    public async Task<IActionResult> StructureLocks(Guid id, CancellationToken cancellationToken)
    {
        var response = await PolicyModel.ReadApprovalStructureLocksAsync(id, true, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(AccessGovernancePolicyPermissions.UpdateAttributes, AccessGovernancePolicyPermissions.Activate, AccessGovernancePolicyPermissions.Deactivate)]
    public async Task<IActionResult> Put(Guid id, [FromBody] PutAccessGovernancePolicyRequest request, CancellationToken cancellationToken)
    {
        var result = await PolicyModel.UpdateAccessAsync(id, request, cancellationToken);
        return StatusCode((int)result.Status, result.Value);
    }

    [HttpPatch("{id}")]
    [PartialUpdateBody(typeof(PutAccessGovernancePolicyRequest))]
    [ResourcePermission(AccessGovernancePolicyPermissions.UpdateAttributes, AccessGovernancePolicyPermissions.Activate, AccessGovernancePolicyPermissions.Deactivate)]
    public async Task<IActionResult> Patch(Guid id, [FromBody] System.Text.Json.JsonElement payload, CancellationToken cancellationToken)
    {
        var result = await PolicyModel.PatchAccessAsync(id, payload, cancellationToken);
        return StatusCode((int)result.Status, result.Value);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(AccessGovernancePolicyPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var result = await PolicyModel.DeleteAsync(nameof(AccessGovernancePolicy), id, reason, cancellationToken);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new ApiMessage(exception.Message));
        }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(AccessGovernancePolicyPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    [HttpPost("preview")]
    [CancellableQuery]
    public async Task<ActionResult<AccessGovernancePolicyPreviewDto>> Preview(
        [FromBody] SaveAccessGovernancePolicyRequest request,
        [FromQuery] Guid? excludedPolicyId = null,
        CancellationToken cancellationToken = default
    )
    {
        var excludedPolicyInternalId = default(long?);
        if (excludedPolicyId.HasValue)
        {
            var excluded = await Crud.GetByPublicIdAsync(excludedPolicyId.Value, cancellationToken);
            if (excluded is null)
            {
                return NotFound();
            }
            excludedPolicyInternalId = excluded.Id;
        }
        var resolved = await ResolveAsync(request, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return ResolutionError(resolved);
        }
        try
        {
            return Ok(await _policies.PreviewAsync(resolved.Value!, excludedPolicyInternalId, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new ApiMessage(exception.Message));
        }
    }

    [HttpGet("catalog/technicalroles")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>>> SearchTechnicalRoles(
        [FromQuery] string? search = null,
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] Guid? businessApplicationId = null,
        [FromQuery] string? connectorType = null,
        [FromQuery] Guid? connectorId = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _policies.SearchTechnicalRolesAsync(
               search,
               technicalPlatformId,
               businessApplicationId,
               connectorType,
               connectorId,
               cancellationToken));
    }

    [HttpGet("catalog/technicalpermissions")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>>> SearchTechnicalPermissions(
        [FromQuery] string? search = null,
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] Guid? businessApplicationId = null,
        [FromQuery] string? connectorType = null,
        [FromQuery] Guid? connectorId = null,
        [FromQuery] string? technicalAction = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _policies.SearchTechnicalPermissionsAsync(
               search,
               technicalPlatformId,
               businessApplicationId,
               connectorType,
               connectorId,
               technicalAction,
               cancellationToken));
    }

    [HttpGet("catalog/technicalactions")]
    public async Task<ActionResult<IReadOnlyList<string>>> SearchTechnicalActions(
        [FromQuery] Guid? technicalPlatformId = null,
        [FromQuery] Guid? businessApplicationId = null,
        [FromQuery] string? connectorType = null,
        [FromQuery] Guid? connectorId = null,
        CancellationToken cancellationToken = default,
        [FromQuery] string? minimumCriticality = null
    )
    {
        return Ok(await _policies.SearchTechnicalActionsAsync(
            technicalPlatformId,
            businessApplicationId,
            connectorType,
            connectorId,
            cancellationToken,
            minimumCriticality));
    }

    [HttpGet("effective/technicalroles/{technicalRoleId}")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public async Task<ActionResult<EffectiveAccessGovernancePolicyDto>> GetEffectiveForTechnicalRole(
        Guid technicalRoleId,
        [FromQuery] string operation = "Grant",
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _policies.ResolveForTechnicalRoleAsync(technicalRoleId, operation, cancellationToken));
    }

    [HttpGet("effective/technicalpermissions/{technicalPermissionId}")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public async Task<ActionResult<EffectiveAccessGovernancePolicyDto>> GetEffectiveForTechnicalPermission(
        Guid technicalPermissionId,
        [FromQuery] string operation = "Grant",
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _policies.ResolveForTechnicalPermissionAsync(technicalPermissionId, operation, cancellationToken));
    }
}
