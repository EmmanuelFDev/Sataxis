using SATAxis.Api.Middleware;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Auth;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accountpolicies")]
[Authorize]
public sealed class AccountPoliciesController(IAccountPolicyService policies, IResourcePermissionEvaluator permissions) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AccountPolicyView>> Get([FromQuery] Guid? connectorId, CancellationToken cancellationToken)
    {
        var grants = await permissions.ReadCurrentAsync(cancellationToken);
        var managesGovernance = grants.Contains(ConfigurationPermissions.ManageGovernance);
        var canRead = connectorId.HasValue
            ? grants.Contains(ConnectorPermissions.Read) && (managesGovernance || grants.Contains(ConnectorPermissions.UpdateAttributes))
            : managesGovernance || grants.Contains(ConnectorPermissions.Read)
                && (grants.Contains(ConnectorPermissions.Create) || grants.Contains(ConnectorPermissions.UpdateAttributes));
        if (!canRead) return Forbid();
        try { return Ok(await policies.ReadAsync(connectorId, cancellationToken)); }
        catch (AccountNamePolicyException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("preview")]
    [ResourcePermission(AccountPermissions.EvaluateNamePolicy)]
    [ResourcePermission(PersonPermissions.Read)]
    [ResourcePermission(AccountPermissions.Read)]
    [CancellableQuery]
    public async Task<ActionResult<AccountPolicyPreview>> Preview(AccountPolicyPreviewRequest request, CancellationToken cancellationToken)
        => Ok(await policies.PreviewAsync(request, cancellationToken));
}
