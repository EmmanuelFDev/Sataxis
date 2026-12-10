using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/persons/{personId}/applicationconnectoraccountrecipients")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(AccountPermissions.ReadRecipients)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonApplicationConnectorAccountRecipientsController : ControllerBase
{
    private IManualBusinessActionService ManualActions => _manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales.");
    private readonly IManualBusinessActionService? _manualActions;
    private readonly IApplicationConnectorAccountRecipientAccessService _service;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly IMainAccountService? _mainAccounts;
    private readonly IAccountModelService? _accountModels;

    public PersonApplicationConnectorAccountRecipientsController(
        IApplicationConnectorAccountRecipientAccessService service,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IMainAccountService? mainAccounts = null,
        IAccountModelService? accountModels = null,
        IManualBusinessActionService? manualActions = null
    )
    {
        _manualActions = manualActions;
        _service = service;
        _realtime = realtime;
        _mainAccounts = mainAccounts;
        _accountModels = accountModels;
    }

    [HttpGet("mainaccount")]
    public async Task<IActionResult> GetMainAccount(Guid personId, CancellationToken cancellationToken)
        => Ok(await (_mainAccounts ?? throw new InvalidOperationException("No está disponible el servicio de Cuenta principal."))
            .ReadAsync(personId, cancellationToken));

    [HttpPut("mainaccount")]
    [ResourcePermission(AccountPermissions.UpdateMainAccount)]
    public async Task<IActionResult> ChangeMainAccount(Guid personId, [FromBody] ChangeMainAccountRequest request,
        CancellationToken cancellationToken)
        => await ToMutatingActionResultAsync(await (_mainAccounts
            ?? throw new InvalidOperationException("No está disponible el servicio de Cuenta principal."))
            .ChangeAsync(personId, request, cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Get(
        Guid personId,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.GetAsync(personId, cancellationToken));
    }

    [HttpPost("accounts/{accountId}/connectors")]
    [ResourcePermission(AccountPermissions.UpdateConnectors)]
    public async Task<IActionResult> AddConnector(
        Guid personId,
        Guid accountId,
        [FromBody] AddPersonAccountConnectorRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await _service.AddConnectorAsync(personId, accountId, request, cancellationToken));
    }

    [HttpPost("accounts")]
    [ResourcePermission(AccountPermissions.Create, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> CreateAccounts(
        Guid personId,
        [FromBody] CreatePersonAccountsByConnectorRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await _service.CreateAccountsByConnectorAsync(personId, request, cancellationToken));
    }

    [HttpPost("accounts/approval-preview")]
    [CancellableQuery]
    [ResourcePermission(AccountPermissions.Create, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> PreviewAccountCreationApprovals(Guid personId, [FromBody] CreatePersonAccountsByConnectorRequest request,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct)
    {
        if (actor.SysUserPublicId is not Guid requester) return Forbid();
        try
        {
            var result = await _service.PreviewAccountCreationApprovalsAsync(personId, request, requester, ct);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("accounts/{accountId}/update")]
    [HttpPut("accounts/{accountId}")]
    [ResourcePermission(AccountPermissions.UpdateAttributes, AccountPermissions.Activate, AccountPermissions.Deactivate, AccountPermissions.UpdateConnectors, AccountPermissions.UpdateMainAccount, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> UpdateAccount(
        Guid personId,
        Guid accountId,
        [FromBody] PutAccountRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await _service.UpdateAccountAsync(personId, accountId, request, cancellationToken));
    }

    [HttpPatch("accounts/{accountId}")]
    [PartialUpdateBody(typeof(PutAccountRequest))]
    [ResourcePermission(AccountPermissions.UpdateAttributes, AccountPermissions.Activate, AccountPermissions.Deactivate, AccountPermissions.UpdateConnectors, AccountPermissions.UpdateMainAccount, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> PatchAccount(Guid personId, Guid accountId,
        [FromBody] System.Text.Json.JsonElement payload, CancellationToken cancellationToken)
        => await ToMutatingActionResultAsync(
            await _service.PatchAccountAsync(personId, accountId, payload, cancellationToken));

    [HttpPut("accounts/{accountId}/model")]
    [ResourcePermission(AccountPermissions.UpdateAttributes, AccountPermissions.Activate, AccountPermissions.Deactivate, AccountPermissions.UpdateConnectors, AccountPermissions.UpdateMainAccount, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> SaveAccountModel(Guid personId, Guid accountId,
        [FromBody] SaveAccountModelRequest request, CancellationToken cancellationToken)
        => await ToMutatingActionResultAsync(await (_accountModels
            ?? throw new InvalidOperationException("No está disponible el servicio del modelo de Cuenta."))
            .SaveModelAsync(personId, accountId, request, cancellationToken));

    [HttpPost("accounts/{accountId}/model/approval-preview")]
    [CancellableQuery]
    [ResourcePermission(AccountPermissions.UpdateAttributes, AccountPermissions.Activate, AccountPermissions.Deactivate, AccountPermissions.UpdateConnectors, AccountPermissions.UpdateMainAccount, AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> PreviewAccountModelApprovals(Guid personId, Guid accountId, [FromBody] SaveAccountModelRequest request,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct)
    {
        if (actor.SysUserPublicId is not Guid requester) return Forbid();
        if (_accountModels is null) throw new InvalidOperationException("No está disponible el servicio del modelo de Cuenta.");
        try
        {
            var result = await _accountModels.PreviewAccountModelApprovalsAsync(personId, accountId, request, requester, ct);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.DataAnnotations.ValidationException)
        { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("accounts/{accountId}/synchronize/approval-preview")]
    [CancellableQuery]
    [ResourcePermission(AccountPermissions.SynchronizeAccess)]
    public async Task<IActionResult> PreviewSynchronizationApprovals(Guid personId, Guid accountId,
        [FromQuery] Guid? applicationId, [FromQuery] Guid? connectorId,
        [FromServices] ICurrentSysUserService requester, CancellationToken ct)
    {
        if (requester.SysUserPublicId is not Guid userId) return Forbid();
        try
        {
            var result = await ManualActions.PreviewAccountSynchronizationAsync(personId, accountId, applicationId, connectorId, userId, ct);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("accounts/{accountId}/synchronize")]
    [ResourcePermission(AccountPermissions.SynchronizeAccess)]
    public async Task<IActionResult> SynchronizeAccount(Guid personId, Guid accountId,
        [FromBody] SynchronizeApplicationConnectorAccountRecipientAccessRequest request, CancellationToken cancellationToken)
        => await ToMutatingActionResultAsync(await ManualActions.RequestAccountSynchronizationAsync(
            personId, accountId, null, null, request.Reason, cancellationToken));

    [HttpPost("accounts/{accountId}/applications/{businessApplicationId}/connectors/{connectorId}/synchronize")]
    [ResourcePermission(AccountPermissions.SynchronizeAccess)]
    public async Task<IActionResult> Synchronize(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        [FromBody] SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await ManualActions.RequestAccountSynchronizationAsync(personId, accountId, businessApplicationId, connectorId, request.Reason, cancellationToken));
    }

    [HttpPost("accounts/{accountId}/applications/{businessApplicationId}/connectors/{connectorId}/unlink")]
    [ResourcePermission(AccountPermissions.UpdateConnectors)]
    [ResourcePermission(AccountPermissions.ManageRecipients)]
    public async Task<IActionResult> Unlink(
        Guid personId,
        Guid accountId,
        Guid businessApplicationId,
        Guid connectorId,
        [FromBody] SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await _service.UnlinkAsync(personId, accountId, businessApplicationId, connectorId, request, cancellationToken));
    }

    [HttpPost("accounts/{accountId}/delete")]
    [ResourcePermission(AccountPermissions.Delete)]
    public async Task<IActionResult> DeleteAccount(
        Guid personId,
        Guid accountId,
        [FromBody] ChangePersonAccountStatusRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToMutatingActionResultAsync(
            await _service.DeleteAccountAsync(personId, accountId, request, cancellationToken));
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }

    private async Task<ObjectResult> ToMutatingActionResultAsync(
        UseCaseResponse response
    )
    {
        var result = ToActionResult(response);
        if (result.StatusCode is >= StatusCodes.Status200OK and < StatusCodes.Status300MultipleChoices
            && _realtime is not null)
        {
            await _realtime.PublishListCompositionAsync(
                "ApplicationConnectorAccountRecipient");
        }
        return result;
    }
}
