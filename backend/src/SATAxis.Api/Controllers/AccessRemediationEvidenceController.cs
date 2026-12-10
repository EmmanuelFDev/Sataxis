using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessremediationevidence")]
[ResourcePermission(ChangeTaskPermissions.Read)]
public sealed class AccessRemediationEvidenceController
    : DynamicSearchController<AccessRemediationEvidence, AccessRemediationEvidenceDynamicQueryDto>
{
    public AccessRemediationEvidenceController(
        IDynamicEntityQueryService<AccessRemediationEvidence> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
