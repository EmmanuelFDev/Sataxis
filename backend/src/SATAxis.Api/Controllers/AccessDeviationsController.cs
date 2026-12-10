using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessdeviations")]
[ResourcePermission(AccessDeviationPermissions.Read)]
public sealed class AccessDeviationsController : DynamicEntityQueryController<AccessDeviation, AccessDeviationDynamicQueryDto>
{
    private IManualBusinessActionService ManualActions => _manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales.");
    private readonly IManualBusinessActionService? _manualActions;
    private readonly IAccessReconciliationService _service;
    private readonly IAccessCatalogPublicBoundaryService _publicBoundary;
    private readonly IApplicationConnectorAccountRecipientAccessService _recipientAccounts;
    public AccessDeviationsController(
        IAccessReconciliationService service,
        IAccessCatalogPublicBoundaryService publicBoundary,
        IApplicationConnectorAccountRecipientAccessService recipientAccounts,
        ICrudService<AccessDeviation> crud,
        IDynamicEntityQueryService<AccessDeviation> dynamicQueries,
        IManualBusinessActionService? manualActions = null
    )
        : base(crud, dynamicQueries)
    {
        _manualActions = manualActions;
        _service = service;
        _publicBoundary = publicBoundary;
        _recipientAccounts = recipientAccounts;
    }
    [HttpGet] public async Task<IActionResult> List(
        CancellationToken ct
    )
    {
        return Ok(await _publicBoundary.ToResponsesAsync(await _service.GetAccessDeviationsAsync(ct), ct));
    }
    [HttpGet("{id}")] public async Task<IActionResult> Get(
        Guid id,
        CancellationToken ct
    )
    {
        return await ToActionResultAsync(await _service.GetAccessDeviationAsync(id, ct), ct);
    }
    [HttpGet("page")]
    public async Task<IActionResult> Page([FromQuery] AccessDeviationPageQuery query,
        [FromServices] IAccessDeviationQueryService queries, CancellationToken ct)
    {
        try { return Ok(await queries.GetPageAsync(query, ct)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [HttpGet("{id}/recipientaccounts")]
    public async Task<IActionResult> RecipientAccounts(Guid id, [FromServices] IAccessDeviationQueryService queries, CancellationToken ct)
        => Ok(await queries.GetRecipientAccountsAsync(id, ct));
    [HttpGet("{id}/recipientcauses")]
    public async Task<IActionResult> RecipientCauses(Guid id, [FromServices] IAccessDeviationQueryService queries, CancellationToken ct)
        => Ok(await queries.GetRecipientCausesAsync(id, ct));
    [HttpGet("recipientusers")]
    [ResourcePermission(AccessDeviationPermissions.Assign)]
    public async Task<IActionResult> RecipientUsers([FromServices] IAccessDeviationQueryService queries,
        string? search, Guid? selectedUserId, CancellationToken ct, int page = 1, int pageSize = 30)
        => Ok(await queries.GetRecipientUserOptionsAsync(search, page, pageSize, selectedUserId, ct));
    [HttpPost("{id}/assign")]
    [ResourcePermission(AccessDeviationPermissions.Assign)]
    public async Task<IActionResult> Assign(
        Guid id,
        [FromBody] AccessDeviationActionRequest request,
        CancellationToken ct
    )
    {
        return await ExecuteCommandAsync(() => _service.AssignAccessDeviationAsync(id, request, ct), ct);
    }
    [HttpPost("{id}/falsepositive")]
    [ResourcePermission(AccessDeviationPermissions.MarkFalsePositive)]
    public async Task<IActionResult> FalsePositive(
        Guid id,
        [FromBody] AccessDeviationActionRequest request,
        CancellationToken ct
    )
    {
        return await ExecuteGovernedCommandAsync(() => ManualActions.RequestDeviationDecisionAsync(id, ExecutionOperationTypes.MarkFalsePositive, request, ct));
    }
    [HttpPost("{id}/acceptrisk")]
    [ResourcePermission(AccessDeviationPermissions.AcceptRisk)]
    public async Task<IActionResult> AcceptRisk(
        Guid id,
        [FromBody] AccessDeviationActionRequest request,
        CancellationToken ct
    )
    {
        return await ExecuteGovernedCommandAsync(() => ManualActions.RequestDeviationDecisionAsync(id, ExecutionOperationTypes.AcceptRisk, request, ct));
    }
    [HttpPost("{id}/recipientaccount")]
    [ResourcePermission(AccessDeviationPermissions.ResolveRecipient)]
    public async Task<IActionResult> ResolveRecipientAccount(
        Guid id,
        [FromBody] ResolveRecipientAccountDeviationRequest request,
        CancellationToken ct
    )
    {
        return ToActionResult(await _recipientAccounts.ResolveRecipientAccountDeviationAsync(id, request, ct));
    }

    [HttpGet("{id}/logicalaccountrequirement")]
    [ResourcePermission(AccessDeviationPermissions.ResolveRecipient)]
    public async Task<IActionResult> GetLogicalAccountRequirement(Guid id, CancellationToken ct)
        => ToActionResult(await _recipientAccounts.GetDeferredLogicalAccountRequirementAsync(id, ct));

    [HttpPost("{id}/logicalaccountrequirement")]
    [ResourcePermission(AccessDeviationPermissions.ResolveRecipient)]
    public async Task<IActionResult> ResolveLogicalAccountRequirement(
        Guid id,
        [FromBody] ResolveDeferredLogicalAccountRequirementRequest request,
        CancellationToken ct)
        => ToActionResult(await _recipientAccounts.ResolveDeferredLogicalAccountRequirementAsync(id, request, ct));

    private async Task<IActionResult> ExecuteGovernedCommandAsync(Func<Task<UseCaseResponse>> operation)
    {
        try { return ToActionResult(await operation()); }
        catch (System.ComponentModel.DataAnnotations.ValidationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    private async Task<IActionResult> ExecuteCommandAsync(Func<Task<AccessDeviation?>> operation, CancellationToken ct)
    {
        try { return await ToActionResultAsync(await operation(), ct); }
        catch (System.ComponentModel.DataAnnotations.ValidationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    private async Task<IActionResult> ToActionResultAsync(
        AccessDeviation? entity,
        CancellationToken cancellationToken
    )
    {
        return entity is null ? NotFound() : Ok(await _publicBoundary.ToResponseAsync(entity, cancellationToken));
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
