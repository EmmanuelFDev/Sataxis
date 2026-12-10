using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/saphrbulkload")]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class SapHrBulkLoadController : ControllerBase
{
    private readonly ISapHrRunQueryService _runs;
    public SapHrBulkLoadController(
        ISapHrRunQueryService runs
    )
    {
        _runs = runs;
    }

    [HttpGet("template")]
    [HttpGet("/api/saphr/template")]
    public IActionResult Template()
    {
        return Ok(new
               {
                   requiredColumns = new[] { "legajo", "usuario", "nombre", "apellido", "email", "empresa", "unidadOrganizativa", "posicion" },
                   optionalColumns = new[] { "codigoUnidadOrganizativa", "tipoUnidadOrganizativa", "unidadOrganizativaPadre", "estadoLaboral" }
               });
    }

    [HttpGet("runs")]
    [HttpGet("/api/saphr/runs")]
    public async Task<IActionResult> Runs(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _runs.GetRecentRunsAsync(cancellationToken: cancellationToken));
    }

    [HttpPost("import")]
    [HttpPost("/api/saphr/import")]
    public IActionResult Import(
        [FromBody] SapHrImportRequest request
    )
    {
        return StatusCode(StatusCodes.Status501NotImplemented, new { error = "La importación SAP HR requiere conector configurado." });
    }
}
