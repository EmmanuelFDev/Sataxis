using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/enterpriseconnectors")]
[Authorize]
[ResourcePermission(ConnectorPermissions.Read)]
public sealed class EnterpriseConnectorsController : ControllerBase
{
    private readonly IEnterpriseConnectorService _service;
    public EnterpriseConnectorsController(
        IEnterpriseConnectorService service
    )
    {
        _service = service;
    }
    [HttpPost("test")]
    [ResourcePermission(ConnectorPermissions.TestConnection)]
    public async Task<IActionResult> Test(
        [FromBody] EnterpriseConnectorTestRequest request,
        CancellationToken ct
    )
    {
        return Ok(await _service.TestConfigurationAsync(request, ct));
    }
    [HttpGet("describe")] public async Task<IActionResult> Describe(
        CancellationToken ct
    )
    {
        return Ok(await _service.DescribeAsync(ct));
    }
}
