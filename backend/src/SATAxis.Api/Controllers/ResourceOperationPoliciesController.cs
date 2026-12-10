using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/resource-operation-policies")]
public sealed class ResourceOperationPoliciesController(IResourcePermissionEvaluator permissions,
    IAccessChangeTaskApplicationService tasks) : ControllerBase
{
    [HttpGet("reason-mode")]
    public async Task<IActionResult> GetReasonMode(CancellationToken cancellationToken)
    {
        var mode = await tasks.GetGeneralOperationReasonModeAsync(cancellationToken);
        return Ok(new { mode = mode.ToString() });
    }

    [HttpGet("{entityType}")]
    public async Task<IActionResult> Get(string entityType, CancellationToken cancellationToken)
    {
        var formalAssignment = entityType == nameof(PersonOrganizationalAssignment);
        var read = formalAssignment ? PersonPermissions.Read : ResourcePermissionCatalog.Key(entityType, "Read");
        if (!ResourcePermissionCatalog.IsAssignable(read)) return NotFound();
        var grants = (await permissions.ReadCurrentAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        if (!grants.Contains(read)) return Forbid();

        var settings = await tasks.GetActionGovernanceSettingsAsync(cancellationToken);
        var effectiveEntity = formalAssignment ? nameof(Person) : entityType;
        var actionPolicies = settings.ActionPolicies.Where(policy => policy.EntityType == effectiveEntity
                && (formalAssignment
                    ? policy.OperationType == ExecutionOperationTypes.RemoveOrganizationalAssignment
                        && grants.Contains(PersonPermissions.CancelOrganizationalSchedule)
                    : grants.Contains(ResourcePermissionCatalog.Key(policy.PolicyEntityType ?? entityType,
                        policy.PolicyOperationType ?? policy.OperationType))
                        || entityType == nameof(Connector) && policy.OperationType == ExecutionOperationTypes.UpdateAttributes
                        && grants.Contains(ConnectorPermissions.ConfigureOperations)
                        || policy.OperationType == ExecutionOperationTypes.UpdateAttributes
                        && (entityType is nameof(TechnicalRole) or nameof(TechnicalPermission))
                        && grants.Contains(ResourcePermissionCatalog.Key(entityType, "ConfigureOperations"))))
            .Select(policy => new { EntityType = entityType, OperationType = formalAssignment ? ExecutionOperationTypes.Delete : policy.OperationType,
                policy.Mode, policy.RequiredApprovalCount,
                policy.OperationReasonMode, policy.OperationReasonRequiredByApproval }).ToArray();
        return Ok(new { actionPolicies });
    }
}
