using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/securitymatrixapprovals")]
[ResourcePermission(SecurityMatrixPermissions.Read)]
public sealed class SecurityMatrixApprovalsController
    : DynamicSearchController<SecurityMatrixApproval, SecurityMatrixApprovalDynamicQueryDto>
{
    public SecurityMatrixApprovalsController(
        IDynamicEntityQueryService<SecurityMatrixApproval> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
