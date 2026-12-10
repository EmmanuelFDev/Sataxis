using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationcampaignruns")]
[ResourcePermission(CertificationCampaignPermissions.ReadRawCatalog)]
public sealed class CertificationCampaignRunsController
    : DynamicEntityQueryController<CertificationCampaignRun, CertificationCampaignRunDynamicQueryDto>
{
    public CertificationCampaignRunsController(
        ICrudService<CertificationCampaignRun> crud,
        IDynamicEntityQueryService<CertificationCampaignRun> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
