using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/sodrules")]
[ResourcePermission(SoDRulePermissions.Read)]
public sealed class SoDRulesController : DynamicPublicDtoCrudController<SoDRule, SoDRuleResponse, SaveSoDRuleRequest, SoDRuleDynamicQueryDto>
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly IAccessCatalogPublicBoundaryService _publicBoundary;
    private readonly ISoDRuleLifecycleService _lifecycle;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public SoDRulesController(
        ICrudService<SoDRule> crud,
        IAccessCatalogPublicBoundaryService publicBoundary,
        ISoDRuleLifecycleService lifecycle,
        IDynamicEntityQueryService<SoDRule> dynamicQueries,
        ICatalogUpdateExecution updateExecution,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _publicBoundary = publicBoundary;
        _lifecycle = lifecycle;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    protected override Task<OperationResult<SoDRule>> ResolveAsync(
        SaveSoDRuleRequest request,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<SoDRuleResponse> ToResponseAsync(
        SoDRule entity,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<SoDRuleResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDRule> entities,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpPost]
    [ResourcePermission(SoDRulePermissions.Create)]
    public override async Task<ActionResult<SoDRuleResponse>> Create([FromBody] SaveSoDRuleRequest request, CancellationToken cancellationToken)
    {
        var result = await _lifecycle.SaveDefinitionAsync(null, request, cancellationToken: cancellationToken);
        if (result.Status != OperationStatus.Success) return this.ToOkOrErrorActionResult(result);
        if (_realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SoDRuleEntityType, result.Value!.Id, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<SoDRuleResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var current = await _lifecycle.GetDefinitionAsync(id, cancellationToken);
        return current is null ? NotFound() : Ok(current);
    }

    [NonAction]
    public override Task<ActionResult<SoDRuleResponse>> Update(Guid id, SaveSoDRuleRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [NonAction]
    public override Task<ActionResult<SoDRuleResponse>> UpdateViaPost(Guid id, SaveSoDRuleRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [HttpPut("{id}")]
    [ResourcePermission(SoDRulePermissions.UpdateAttributes, SoDRulePermissions.Activate, SoDRulePermissions.Deactivate)]
    public async Task<ActionResult<SoDRuleResponse>> Replace(Guid id, [FromBody] PutSoDRuleRequest request, CancellationToken cancellationToken)
    {
        var result = await _lifecycle.SaveDefinitionAsync(id, request.ToSaveRequest(), request, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.SoDRuleEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(SoDRulePermissions.UpdateAttributes, SoDRulePermissions.Activate, SoDRulePermissions.Deactivate)]
    public Task<ActionResult<SoDRuleResponse>> ReplaceViaPost(Guid id, [FromBody] PutSoDRuleRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(SoDRulePermissions.UpdateAttributes, SoDRulePermissions.Activate, SoDRulePermissions.Deactivate)]
    public async Task<ActionResult<SoDRuleResponse>> Patch(Guid id, [FromBody] PatchRequest<PutSoDRuleRequest> request, CancellationToken cancellationToken)
    {
        var current = await _lifecycle.GetDefinitionAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion)) return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutSoDRuleRequest incoming;
        try { incoming = PartialUpdateContract<PutSoDRuleRequest>.Apply(PutSoDRuleRequest.From(current), request, _jsonOptions); }
        catch (Exception error) when (error is JsonException or ValidationException) { return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." }); }
        return await Replace(id, incoming, cancellationToken);
    }

    [HttpGet("governedstates")]
    public async Task<ActionResult<IReadOnlyList<GovernedEntityStateDto>>> GovernedStates(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _lifecycle.GetGovernedStatesAsync(cancellationToken));
    }

    protected override async Task<UseCaseResponse?> ValidateCatalogUpdateAsync(SoDRule entity, SoDRule current, CancellationToken cancellationToken)
    {
        // La edición administrativa no reemplaza la evidencia de la matriz de origen.
        entity.SuggestedBySecurityMatrixVersionId = current.SuggestedBySecurityMatrixVersionId;
        return await _lifecycle.ValidateMutationAsync(current.PublicId, cancellationToken)
            ?? await _publicBoundary.ValidateSoDRuleScopeAsync(entity, cancellationToken);
    }

    [ResourcePermission(SoDRulePermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteAsync(id, cancellationToken, reason);
            if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
                await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.SoDRuleEntityType, id, cancellationToken);
            return ToActionResult(response);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(SoDRulePermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
