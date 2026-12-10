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
[Route("api/certificationitems")]
[ResourcePermission(CertificationCampaignPermissions.ReadRawCatalog)]
public sealed class CertificationItemsController : DynamicEntityQueryController<CertificationItem, CertificationItemDynamicQueryDto>
{
    private readonly ICertificationService _service;
    public CertificationItemsController(
        ICertificationService service,
        ICrudService<CertificationItem> crud,
        IDynamicEntityQueryService<CertificationItem> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
        _service = service;
    }
    [HttpGet("{id}")] public async Task<IActionResult> Get(
        Guid id,
        CancellationToken ct
    )
    {
        return (await _service.GetPublicItemAsync(id, ct)) is { } x ? Ok(x) : NotFound();
    }
}
