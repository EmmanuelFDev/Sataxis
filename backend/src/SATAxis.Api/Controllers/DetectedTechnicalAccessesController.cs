using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/detectedtechnicalaccesses")]
[ResourcePermission(AccessReconciliationPermissions.Read)]
public sealed class DetectedTechnicalAccessesController
    : DynamicSearchController<DetectedTechnicalAccess, DetectedTechnicalAccessDynamicQueryDto>
{
    public DetectedTechnicalAccessesController(
        IDynamicEntityQueryService<DetectedTechnicalAccess> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
