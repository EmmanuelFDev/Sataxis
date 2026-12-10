using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/modelchangesubmissions")]
public sealed class ModelChangeSubmissionsController(IAccessChangeTaskApplicationService tasks) : ControllerBase
{
    [HttpGet("{key}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ModelSubmissionReceipt>> Get(Guid key, CancellationToken ct)
    {
        if (key == Guid.Empty) return BadRequest(new { error = "La clave de envío debe ser un identificador válido." });
        return await tasks.FindSubmissionAsync(key, ct) is { } receipt ? Ok(receipt) : NotFound();
    }
}
