using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/detectedidentities")]
[ResourcePermission(PersonPermissions.Read)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class DetectedIdentitiesController
    : DynamicSearchController<DetectedIdentity, DetectedIdentityDynamicQueryDto>
{
    public DetectedIdentitiesController(
        IDynamicEntityQueryService<DetectedIdentity> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
