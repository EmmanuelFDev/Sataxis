using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(WorkerPermissions.Read)]
[Route("api/executionqueue/{id}/recipientretentionreview")]
public sealed class RecipientRetentionReviewResultsController(IRecipientRetentionQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await queries.GetResultsAsync(id, page, pageSize, cancellationToken);
        return result is null ? NotFound(new { message = "No se encontró una revisión de vínculos autorizada." }) : Ok(result);
    }
}
