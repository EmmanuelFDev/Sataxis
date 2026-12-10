using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(ConnectorPermissions.Read)]
[Route("api/connectors/recipientretentiondefaults")]
public sealed class RecipientRetentionDefaultsController(IRecipientRetentionQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<RecipientRetentionDefaults>> Get(CancellationToken ct)
        => Ok(await queries.GetDefaultsAsync(ct));
}
