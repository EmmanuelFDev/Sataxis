using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/platformaccesschangeevidence")]
[ResourcePermission(AccessOperationPermissions.ReadEvidence)]
public sealed class PlatformAccessChangeEvidenceController
    : DynamicSearchController<PlatformAccessChangeEvidence, PlatformAccessChangeEvidenceDynamicQueryDto>
{
    public PlatformAccessChangeEvidenceController(
        IDynamicEntityQueryService<PlatformAccessChangeEvidence> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
