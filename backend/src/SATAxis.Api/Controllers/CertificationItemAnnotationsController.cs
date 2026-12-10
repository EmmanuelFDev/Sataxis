using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationitemannotations")]
[ResourcePermission(CertificationCampaignPermissions.ReadRawCatalog)]
public sealed class CertificationItemAnnotationsController
    : DynamicSearchController<CertificationItemAnnotation, CertificationItemAnnotationDynamicQueryDto>
{
    public CertificationItemAnnotationsController(
        IDynamicEntityQueryService<CertificationItemAnnotation> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
