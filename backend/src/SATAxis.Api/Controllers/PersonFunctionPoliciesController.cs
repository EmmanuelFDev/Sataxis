using SATAxis.Api.Middleware;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.PersonFunctions;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/personfunctionpolicies")]
[Authorize]
public sealed class PersonFunctionPoliciesController(
    IPersonFunctionPolicyService policy, IResourcePermissionEvaluator permissions) : ControllerBase
{
    private static readonly IReadOnlyDictionary<string, DraftPermissions> DraftScopes =
        new Dictionary<string, DraftPermissions>(StringComparer.Ordinal)
        {
            [nameof(OrganizationUnit)] = new(OrganizationUnitPermissions.Read, OrganizationUnitPermissions.Create,
                [OrganizationUnitPermissions.UpdateAttributes, OrganizationUnitPermissions.Move,
                    OrganizationUnitPermissions.Activate, OrganizationUnitPermissions.Deactivate]),
            [nameof(BusinessApplication)] = new(BusinessApplicationPermissions.Read, BusinessApplicationPermissions.Create,
                [BusinessApplicationPermissions.UpdateAttributes, BusinessApplicationPermissions.Activate, BusinessApplicationPermissions.Deactivate]),
            [nameof(TechnicalPlatform)] = new(TechnicalPlatformPermissions.Read, TechnicalPlatformPermissions.Create,
                [TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate]),
            [nameof(AgileTribe)] = new(AgileTribePermissions.Read, AgileTribePermissions.Create,
                [AgileTribePermissions.UpdateAttributes, AgileTribePermissions.Activate, AgileTribePermissions.Deactivate]),
            [nameof(AgileSquad)] = new(AgileSquadPermissions.Read, AgileSquadPermissions.Create,
                [AgileSquadPermissions.UpdateAttributes, AgileSquadPermissions.Activate, AgileSquadPermissions.Deactivate]),
            [nameof(AgileChapter)] = new(AgileChapterPermissions.Read, AgileChapterPermissions.Create,
                [AgileChapterPermissions.UpdateAttributes, AgileChapterPermissions.Activate, AgileChapterPermissions.Deactivate]),
            [nameof(AgileGuild)] = new(AgileGuildPermissions.Read, AgileGuildPermissions.Create,
                [AgileGuildPermissions.UpdateAttributes, AgileGuildPermissions.Activate, AgileGuildPermissions.Deactivate]),
        };

    // Consulta mínima para los editores; no expone el resto de la configuración.
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(new { allowMultipleSimultaneousPersonFunctions = await policy.GetAllowMultipleAsync(cancellationToken) });

    [HttpGet("exclusivepreview")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ConfigurationPermissions.ManageGovernance)]
    public async Task<ActionResult<PersonFunctionPolicyPreview>> PreviewExclusive(CancellationToken cancellationToken)
    {
        var grants = (await permissions.ReadCurrentAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var preview = await policy.PreviewExclusiveAsync(cancellationToken);
        return Ok(VisibleConflicts(preview, grants));
    }

    [HttpPost("draftpreview")]
    [CancellableQuery]
    [ResourcePermission(OrganizationUnitPermissions.Read, BusinessApplicationPermissions.Read, TechnicalPlatformPermissions.Read,
        AgileTribePermissions.Read, AgileSquadPermissions.Read, AgileChapterPermissions.Read, AgileGuildPermissions.Read)]
    public async Task<ActionResult<PersonFunctionPolicyPreview>> PreviewDraft([FromBody] PersonFunctionDraftRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.EntityType) || !DraftScopes.TryGetValue(request.EntityType, out var scope))
            return BadRequest("El tipo de entidad no admite esta consulta de funciones.");

        var granted = (await permissions.ReadCurrentAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var hasWrite = request.EntityId.HasValue ? scope.Edit.Any(granted.Contains) : granted.Contains(scope.Create);
        if (!granted.Contains(scope.Read) || !hasWrite) return Forbid();

        return Ok(VisibleConflicts(await policy.PreviewDraftAsync(request, cancellationToken), granted));
    }

    private static PersonFunctionPolicyPreview VisibleConflicts(PersonFunctionPolicyPreview preview, HashSet<string> granted)
    {
        if (preview.TotalConflicts == 0 || (granted.Contains(PersonPermissions.Read)
            && DraftScopes.Values.All(resource => granted.Contains(resource.Read))))
            return preview;

        return new PersonFunctionPolicyPreview(1,
            ["El cambio propuesto entra en conflicto con la política de responsabilidades."]);
    }

    private sealed record DraftPermissions(string Read, string Create, IReadOnlyList<string> Edit);
}
