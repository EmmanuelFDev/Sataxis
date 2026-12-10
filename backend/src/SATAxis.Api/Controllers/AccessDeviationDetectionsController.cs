using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessdeviationdetections")]
[ResourcePermission(AccessDeviationPermissions.Read)]
public sealed class AccessDeviationDetectionsController
    : DynamicEntityQueryController<AccessDeviationDetection, AccessDeviationDetectionDynamicQueryDto>
{
    public AccessDeviationDetectionsController(
        ICrudService<AccessDeviationDetection> crud,
        IDynamicEntityQueryService<AccessDeviationDetection> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
