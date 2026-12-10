using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalaccessmodels")]
[Authorize]
public sealed class TechnicalAccessModelsController : ControllerBase
{
    private readonly ITechnicalAccessModelService _models;

    public TechnicalAccessModelsController(
        ITechnicalAccessModelService models
    )
    {
        _models = models;
    }

    [HttpGet("resources")]
    [ResourcePermission(TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<TechnicalAccessResourceDefinitionModel>>> GetEligibleResources(
        [FromQuery] Guid connectorId, [FromQuery] Guid? businessApplicationId,
        [FromQuery] string action, CancellationToken cancellationToken)
        => Ok(await _models.GetEligibleResourcesAsync(connectorId, businessApplicationId, action, cancellationToken));

    [HttpGet("applications/{id}")]
    [ResourcePermission(BusinessApplicationPermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public async Task<ActionResult<BusinessApplicationTechnicalAccessModel>> GetBusinessApplicationModel(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await _models.GetBusinessApplicationModelAsync(id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró la Aplicación." }) : Ok(model);
    }

    [HttpGet("technicalroles/{id}")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    public async Task<ActionResult<TechnicalRoleModelReadModel>> GetTechnicalRole(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await _models.GetTechnicalRoleAsync(id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró el Rol Técnico." }) : Ok(model);
    }

    [HttpPost("technicalroles/preview")]
    [HttpPost("technicalroles/{id}/preview")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    [CancellableQuery]
    public async Task<ActionResult<TechnicalRoleResolutionPreviewModel>> PreviewTechnicalRole(
        Guid? id,
        [FromQuery] string operation,
        [FromBody] SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _models.PreviewTechnicalRoleAsync(id, operation, request, cancellationToken));
    }

    [HttpPost("technicalroles")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create)]
    public async Task<ActionResult<TechnicalRoleModelReadModel>> CreateTechnicalRole(
        [FromBody] SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _models.SaveTechnicalRoleAsync(null, request, cancellationToken));
    }

    [HttpPost("technicalroles/approval-preview")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create)]
    [CancellableQuery]
    public Task<ActionResult<ApprovalPreviewDto>> PreviewRoleCreation([FromBody] SaveTechnicalRoleModelRequest request,
        [FromServices] ICurrentSysUserService currentUser, CancellationToken ct)
        => ReadApprovalPreviewAsync(currentUser, requester => _models.PreviewRoleApprovalsAsync(null, request, requester, ct));

    [HttpPost("technicalroles/{id}/approval-preview")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    [CancellableQuery]
    public Task<ActionResult<ApprovalPreviewDto>> PreviewRoleUpdate(Guid id, [FromBody] PatchRequest<PutTechnicalRoleRequest> request,
        [FromServices] ICurrentSysUserService currentUser, CancellationToken ct)
        => ReadApprovalPreviewAsync(currentUser, async requester =>
        {
            var current = await _models.GetTechnicalRoleAsync(id, ct) ?? throw new InvalidOperationException("No se encontró el Rol Técnico.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            var merged = PartialUpdateContract<PutTechnicalRoleRequest>.Apply(PutTechnicalRoleRequest.From(current), request, new(JsonSerializerDefaults.Web));
            Validator.ValidateObject(merged, new(merged), true);
            return await _models.PreviewRoleApprovalsAsync(id, merged.ToSaveRequest(), requester, ct);
        });

    [HttpPut("technicalroles/{id}")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalRoleModelReadModel>> UpdateTechnicalRole(
        Guid id,
        [FromBody] PutTechnicalRoleRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (await _models.GetTechnicalRoleAsync(id, cancellationToken) is null) return NotFound();
            Validator.ValidateObject(request, new(request), true);
            return Ok(await _models.SaveTechnicalRoleAsync(id, request.ToSaveRequest(), cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpPatch("technicalroles/{id}")]
    [ResourcePermission(TechnicalRolePermissions.Read)]
    [ResourcePermission(TechnicalRolePermissions.Create, TechnicalRolePermissions.UpdateAttributes, TechnicalRolePermissions.Activate, TechnicalRolePermissions.Deactivate, TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalRolePermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalRoleModelReadModel>> PatchTechnicalRole(Guid id,
        [FromBody] PatchRequest<PutTechnicalRoleRequest> request, CancellationToken cancellationToken)
    {
        try
        {
            var current = await _models.GetTechnicalRoleAsync(id, cancellationToken);
            if (current is null) return NotFound();
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            var merged = PartialUpdateContract<PutTechnicalRoleRequest>.Apply(PutTechnicalRoleRequest.From(current), request, new(JsonSerializerDefaults.Web));
            return await UpdateTechnicalRole(id, merged, cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpGet("technicalpermissions/{id}")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    public async Task<ActionResult<TechnicalPermissionModelReadModel>> GetTechnicalPermission(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var model = await _models.GetTechnicalPermissionAsync(id, cancellationToken);
        return model is null ? NotFound(new { error = "No se encontró el Permiso Técnico." }) : Ok(model);
    }

    [HttpPost("technicalpermissions")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Create)]
    public async Task<ActionResult<TechnicalPermissionModelReadModel>> CreateTechnicalPermission(
        [FromBody] SaveTechnicalPermissionModelRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _models.SaveTechnicalPermissionAsync(null, request, cancellationToken));
    }

    [HttpPost("technicalpermissions/approval-preview")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Create)]
    [CancellableQuery]
    public Task<ActionResult<ApprovalPreviewDto>> PreviewPermissionCreation([FromBody] SaveTechnicalPermissionModelRequest request,
        [FromServices] ICurrentSysUserService currentUser, CancellationToken ct)
        => ReadApprovalPreviewAsync(currentUser, requester => _models.PreviewPermissionApprovalsAsync(null, request, requester, ct));

    [HttpPost("technicalpermissions/{id}/approval-preview")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    [CancellableQuery]
    public Task<ActionResult<ApprovalPreviewDto>> PreviewPermissionUpdate(Guid id, [FromBody] PatchRequest<PutTechnicalPermissionRequest> request,
        [FromServices] ICurrentSysUserService currentUser, CancellationToken ct)
        => ReadApprovalPreviewAsync(currentUser, async requester =>
        {
            var current = await _models.GetTechnicalPermissionAsync(id, ct) ?? throw new InvalidOperationException("No se encontró el Permiso Técnico.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            var merged = PartialUpdateContract<PutTechnicalPermissionRequest>.Apply(PutTechnicalPermissionRequest.From(current), request, new(JsonSerializerDefaults.Web));
            Validator.ValidateObject(merged, new(merged), true);
            return await _models.PreviewPermissionApprovalsAsync(id, merged.ToSaveRequest(), requester, ct);
        });

    private async Task<ActionResult<ApprovalPreviewDto>> ReadApprovalPreviewAsync(ICurrentSysUserService currentUser,
        Func<Guid, Task<ApprovalPreviewDto>> preview)
    {
        if (currentUser.SysUserPublicId is not Guid requester) return Forbid();
        try { return Ok(await preview(requester)); }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (Exception error) when (error is ValidationException or InvalidOperationException or JsonException)
        { return BadRequest(new { error = error.Message }); }
    }

    [HttpPut("technicalpermissions/{id}")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalPermissionModelReadModel>> UpdateTechnicalPermission(
        Guid id,
        [FromBody] PutTechnicalPermissionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (await _models.GetTechnicalPermissionAsync(id, cancellationToken) is null) return NotFound();
            Validator.ValidateObject(request, new(request), true);
            return Ok(await _models.SaveTechnicalPermissionAsync(id, request.ToSaveRequest(), cancellationToken));
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }

    [HttpPatch("technicalpermissions/{id}")]
    [ResourcePermission(TechnicalPermissionPermissions.Read)]
    [ResourcePermission(TechnicalPermissionPermissions.Create, TechnicalPermissionPermissions.UpdateAttributes, TechnicalPermissionPermissions.Activate, TechnicalPermissionPermissions.Deactivate, TechnicalPermissionPermissions.ConfigureOperations)]
    public async Task<ActionResult<TechnicalPermissionModelReadModel>> PatchTechnicalPermission(Guid id,
        [FromBody] PatchRequest<PutTechnicalPermissionRequest> request, CancellationToken cancellationToken)
    {
        try
        {
            var current = await _models.GetTechnicalPermissionAsync(id, cancellationToken);
            if (current is null) return NotFound();
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), Convert.FromBase64String(current.RowVersion));
            var merged = PartialUpdateContract<PutTechnicalPermissionRequest>.Apply(PutTechnicalPermissionRequest.From(current), request, new(JsonSerializerDefaults.Web));
            return await UpdateTechnicalPermission(id, merged, cancellationToken);
        }
        catch (ResourceVersionConflictException exception) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException) { return BadRequest(new { error = "El campo falta o contiene un valor no admitido por el contrato de actualización." }); }
        catch (System.Text.Json.JsonException) { return BadRequest(new { error = "La configuración contiene un campo no editable o un valor inválido." }); }
    }
}
