using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationcampaigns")]
[ResourcePermission(CertificationCampaignPermissions.ReadRawCatalog)]
public sealed class CertificationCampaignsController : DynamicEntityQueryController<CertificationCampaign, CertificationCampaignDynamicQueryDto>
{
    private readonly ICertificationService _service;
    public CertificationCampaignsController(
        ICertificationService service,
        ICrudService<CertificationCampaign> crud,
        IDynamicEntityQueryService<CertificationCampaign> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
        _service = service;
    }

    [HttpGet("{id}/items")] public async Task<IActionResult> Items(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicItemsAsync(id, ct));
    }
    [HttpGet("{id}/events")] public async Task<IActionResult> Events(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicCampaignEventsAsync(id, ct));
    }

}
