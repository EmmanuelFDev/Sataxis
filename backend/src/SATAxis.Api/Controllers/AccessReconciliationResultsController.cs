using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessreconciliation/results")]
[ResourcePermission(AccessReconciliationPermissions.Read)]
public sealed class AccessReconciliationResultsController
    : DynamicSearchController<AccessReconciliationResult, AccessReconciliationResultDynamicQueryDto>
{
    public AccessReconciliationResultsController(
        IDynamicEntityQueryService<AccessReconciliationResult> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
