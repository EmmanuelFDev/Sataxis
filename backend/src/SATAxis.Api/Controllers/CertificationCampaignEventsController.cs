using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationcampaignevents")]
[ResourcePermission(CertificationCampaignPermissions.ReadRawCatalog)]
public sealed class CertificationCampaignEventsController
    : DynamicSearchController<CertificationCampaignEvent, CertificationCampaignEventDynamicQueryDto>
{
    public CertificationCampaignEventsController(
        IDynamicEntityQueryService<CertificationCampaignEvent> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
