using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Middleware;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize]
[SATAxis.Api.Security.PersonalQueryCancellationAccess]
[Route("api/querycancellations")]
public sealed class QueryCancellationsController(QueryCancellationRegistry registry) : ControllerBase
{
    [HttpPost("{id}")]
    public IActionResult Cancel(Guid id)
    {
        var owner = QueryCancellationRegistry.Owner(User);
        if (owner is null) return Unauthorized();
        registry.Cancel(owner, id);
        return NoContent();
    }
}
