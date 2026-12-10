using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/accounts")]
[ResourcePermission(AccountPermissions.Read)]
public sealed class AccountsController : DynamicPublicDtoCrudController<Account, AccountResponse, SaveAccountRequest, AccountDynamicQueryDto>
{
    private readonly IAccountIdentityApplicationService _accounts;
    private readonly IAccessCatalogPublicBoundaryService _publicBoundary;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public AccountsController(
        ICrudService<Account> crud,
        IDynamicEntityQueryService<Account> dynamicQueries,
        IAccountIdentityApplicationService accounts,
        IAccessCatalogPublicBoundaryService publicBoundary,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _accounts = accounts;
        _publicBoundary = publicBoundary;
        _realtime = realtime;
    }

    [HttpGet]
    public override async Task<ActionResult<PagedResult<AccountResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default)
    {
        var filters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var accountFilter in new[] { "status", "technicalPlatformId", "personId" })
        {
            if (Request.Query.TryGetValue($"filter.{accountFilter}", out var value)
                && !string.IsNullOrWhiteSpace(value))
                filters[accountFilter] = value.ToString();
        }
        foreach (var scopeFilter in new[] { "organizationScopeType", "organizationScopeId", "organizationScopeIncludeDescendants" })
        {
            if (Request.Query.TryGetValue($"filter.{scopeFilter}", out var value))
                filters[scopeFilter] = value.ToString();
        }
        var result = await Crud.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken);
        var items = await _publicBoundary.ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<AccountResponse>(items, result.Total, result.Page, result.PageSize));
    }

    protected override Task<OperationResult<Account>> ResolveAsync(
        SaveAccountRequest request,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<AccountResponse> ToResponseAsync(
        Account entity,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<AccountResponse>> ToResponsesAsync(
        IReadOnlyCollection<Account> entities,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponsesAsync(entities, cancellationToken);
    }

    public override Task<ActionResult<AccountResponse>> Create(
        [FromBody] SaveAccountRequest request,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult<ActionResult<AccountResponse>>(BadRequest(new
               {
                   message = "Las Cuentas deben crearse desde la ficha de la Identidad para aplicar los Conectores habilitados por sus permisos efectivos."
               }));
    }

    public override Task<ActionResult<AccountResponse>> Update(
        Guid id,
        [FromBody] SaveAccountRequest request,
        CancellationToken cancellationToken
    )
    {
        return GovernedMutationRequiredAsync();
    }

    public override Task<ActionResult<AccountResponse>> UpdateViaPost(
        Guid id,
        [FromBody] SaveAccountRequest request,
        CancellationToken cancellationToken
    )
    {
        return GovernedMutationRequiredAsync();
    }

    public override Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return GovernedDeletionRequiredAsync();
    }

    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return GovernedDeletionRequiredAsync();
    }

    [HttpGet("governedstates")]
    public async Task<ActionResult<IReadOnlyList<AccountGovernedStateDto>>> GovernedStates(
        [FromQuery] Guid[] ids,
        CancellationToken cancellationToken = default
    )
    {
        var requested = (ids ?? []).Where(id => id != Guid.Empty).Distinct().ToArray();
        if (requested.Length > 200)
            return BadRequest(new { message = "Se pueden consultar hasta 200 Cuentas visibles por solicitud." });
        return Ok(await _publicBoundary.GetAccountGovernedStatesAsync(requested, cancellationToken));
    }

    [HttpGet("{id}/governeddetail")]
    public async Task<ActionResult<AccountGovernedDetailStateDto>> GovernedDetail(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var detail = await _publicBoundary.GetAccountGovernedDetailAsync(id, cancellationToken);
        return detail is null ? NotFound() : Ok(detail);
    }

    [HttpPost("{id}/linkperson")]
    [ResourcePermission(AccountPermissions.UpdateOwnership)]
    public async Task<IActionResult> LinkPerson(
        Guid id,
        [FromBody] LinkPersonRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultAsync(await _accounts.LinkPersonAsync(id, request.PersonId, cancellationToken,
            request.RowVersion, request.OperationReason), cancellationToken);
    }

    [HttpPost("{id}/unlinkperson")]
    [ResourcePermission(AccountPermissions.UpdateOwnership)]
    public async Task<IActionResult> UnlinkPerson(
        Guid id,
        [FromBody] UnlinkPersonRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultAsync(await _accounts.UnlinkPersonAsync(id, cancellationToken,
            request.RowVersion, request.OperationReason), cancellationToken);
    }

    private async Task<IActionResult> ToActionResultAsync(
        OperationResult<Account> result,
        CancellationToken cancellationToken
    )
    {
        IActionResult response = result.Status switch
        {
            OperationStatus.Success => Ok(await _publicBoundary.ToResponseAsync(result.Value!, cancellationToken)),
            OperationStatus.NotFound => NotFound(new { message = result.Error ?? "Cuenta no encontrada." }),
            OperationStatus.ValidationError => BadRequest(new { message = result.Error }),
            OperationStatus.Conflict => Conflict(new { message = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
        if (result.Status == OperationStatus.Success && _realtime is not null)
        {
            await _realtime.PublishRowChangedAsync(
                ModelActionExecutionPolicies.AccountEntityType,
                result.Value!.PublicId,
                cancellationToken);
        }
        return response;
    }

    private Task<ActionResult<AccountResponse>> GovernedMutationRequiredAsync()
    {
        return Task.FromResult<ActionResult<AccountResponse>>(BadRequest(new
               {
                   message = "La Cuenta y su estado deben modificarse desde la ficha de la Identidad mediante las operaciones gobernadas."
               }));
    }

    private Task<IActionResult> GovernedDeletionRequiredAsync()
    {
        return Task.FromResult<IActionResult>(BadRequest(new
               {
                   message = "La Cuenta debe eliminarse desde la ficha de la Identidad después de completar las revocaciones gobernadas."
               }));
    }
}
