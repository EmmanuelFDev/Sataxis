using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/governedoperations")]
public sealed class GovernedOperationsController : ControllerBase
{
    public sealed record StatesRequest(IReadOnlyList<Guid> Ids);
    private readonly IGovernedEntityStateQueryService _states;
    private readonly IResourcePermissionEvaluator? _permissions;

    public GovernedOperationsController(IGovernedEntityStateQueryService states, IResourcePermissionEvaluator? permissions = null)
    {
        _states = states;
        _permissions = permissions;
    }

    [HttpPost("{entityType}/states")]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<ActionResult<IReadOnlyList<GovernedEntityStateDto>>> GetStates(
        string entityType, [FromBody] StatesRequest request, CancellationToken cancellationToken = default)
    {
        if (!await CanReadAsync(entityType, cancellationToken)) return Forbid();
        if (request.Ids is null || request.Ids.Count > 1000)
            return BadRequest(new { message = "Debe indicar hasta 1.000 identificadores de entidades." });
        var states = await _states.GetManyAsync(entityType, request.Ids, cancellationToken);
        return states is null ? BadRequest(new { message = $"El tipo de recurso gobernado '{entityType}' no está soportado." }) : Ok(states);
    }

    [HttpGet("{entityType}/{entityId}")]
    public async Task<ActionResult<GovernedEntityStateDto>> GetState(
        [FromRoute] string entityType,
        [FromRoute] Guid entityId,
        CancellationToken cancellationToken = default)
    {
        if (!await CanReadAsync(entityType, cancellationToken)) return Forbid();
        var state = await _states.GetAsync(entityType, entityId, cancellationToken);
        return state is null
            ? BadRequest(new { message = $"El tipo de recurso gobernado '{entityType}' no está soportado." })
            : Ok(state);
    }

    private async Task<bool> CanReadAsync(string entityType, CancellationToken ct)
    {
        var canonical = GovernedRealtimeEntityTypes.TryNormalize(entityType, out var normalized) ? normalized : entityType;
        if (UnavailableModelResources.Contains(canonical)) return false;
        var key = canonical is "CertificationCampaign" or "CertificationCampaignRun"
            ? CertificationCampaignPermissions.ReadRawCatalog : GovernedResourceVisibility.ReadPermission(canonical);
        if (key is null) key = ChangeTaskPermissions.Read;
        return _permissions is not null && (await _permissions.ReadCurrentAsync(ct)).Contains(key, StringComparer.Ordinal);
    }
}
