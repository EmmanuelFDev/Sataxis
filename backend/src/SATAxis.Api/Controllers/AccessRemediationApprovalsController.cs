using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessremediationapprovals")]
[Authorize]
[SATAxis.Api.Security.AccessTaskReadPermission]
public sealed class AccessRemediationApprovalsController
    : DynamicSearchController<AccessRemediationApproval, AccessRemediationApprovalDynamicQueryDto>
{
    public AccessRemediationApprovalsController(
        IDynamicEntityQueryService<AccessRemediationApproval> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
