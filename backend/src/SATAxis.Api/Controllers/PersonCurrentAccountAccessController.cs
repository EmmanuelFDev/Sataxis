using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/persons/{personId}/currentaccountaccess")]
[ResourcePermission(PersonPermissions.Read)]
[ResourcePermission(AccountPermissions.Read)]
public sealed class PersonCurrentAccountAccessController : ControllerBase
{
    private readonly IApplicationConnectorAccountRecipientAccessService _recipients;

    public PersonCurrentAccountAccessController(IApplicationConnectorAccountRecipientAccessService recipients)
    {
        _recipients = recipients;
    }

    [HttpGet]
    public async Task<IActionResult> Get(Guid personId, CancellationToken cancellationToken)
    {
        var result = await _recipients.GetAsync(personId, cancellationToken);
        if (result.Status != UseCaseHttpStatus.Ok)
            return StatusCode((int)result.Status, result.Value);
        if (result.Value is not ApplicationConnectorAccountRecipientAccessWorkspace workspace
            || workspace.PersonId != personId)
            return StatusCode(500, new { message = "No se pudo obtener el estado de accesos de la Identidad." });

        return Ok(workspace.Items
            .Where(recipient => recipient.Status != "Deleted")
            .SelectMany(recipient => recipient.Access.Select(access => new PersonCurrentAccountAccessItem(
                recipient.AccountId,
                recipient.AccountName,
                recipient.BusinessApplicationId,
                recipient.ApplicationName,
                recipient.ConnectorId,
                recipient.ConnectorName,
                access.AccessType,
                access.AccessId,
                access.Classification)))
            .Concat(workspace.Associations.Where(item => !item.HasRecipient).SelectMany(item => item.Access.Select(access =>
                new PersonCurrentAccountAccessItem(item.AccountId, item.AccountName, item.BusinessApplicationId,
                    item.ApplicationName, item.ConnectorId, item.ConnectorName, access.AccessType, access.AccessId, access.Classification))))
            .ToArray());
    }
}
