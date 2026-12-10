using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accounts")]
[ResourcePermission(AccountPermissions.Read)]
public sealed class AccountViewDetailController : ControllerBase
{
    private readonly IAccessCatalogPublicBoundaryService _accounts;
    private readonly IApplicationConnectorAccountRecipientAccessService _recipients;

    public AccountViewDetailController(
        IAccessCatalogPublicBoundaryService accounts,
        IApplicationConnectorAccountRecipientAccessService recipients)
    {
        _accounts = accounts;
        _recipients = recipients;
    }

    [HttpGet("{id}/viewdetail")]
    public async Task<ActionResult<AccountViewDetailResponse>> Get(
        Guid id,
        CancellationToken cancellationToken)
    {
        var detail = await _accounts.GetAccountGovernedDetailAsync(id, cancellationToken);
        if (detail is null || detail.Account.IsDeleted)
            return NotFound(new { message = "No se encontró la Cuenta." });

        if (detail.Account.PersonId is not Guid personId)
            return Ok(new AccountViewDetailResponse(detail, false, [], []));

        var result = await _recipients.GetAsync(personId, cancellationToken);
        if (result.Status != UseCaseHttpStatus.Ok)
            return StatusCode((int)result.Status, result.Value);
        if (result.Value is not ApplicationConnectorAccountRecipientAccessWorkspace workspace
            || workspace.PersonId != personId)
            return StatusCode(500, new { message = "No se pudo obtener el detalle de accesos de la Cuenta." });

        return Ok(new AccountViewDetailResponse(
            detail,
            true,
            AccountViewDetailProjection.Create(id, detail.Account.TechnicalPlatformId, workspace),
            workspace.Items.Where(item => item.AccountId == id && item.Status != "Deleted").ToArray())
        { Associations = workspace.Associations.Where(item => item.AccountId == id).ToArray(),
          ExpectedCalculationAvailable = workspace.ExpectedCalculationAvailable });
    }
}
