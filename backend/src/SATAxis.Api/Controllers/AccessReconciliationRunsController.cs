using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessreconciliation/runs")]
[ResourcePermission(AccessReconciliationPermissions.Read)]
public sealed class AccessReconciliationRunsController
    : DynamicEntityQueryController<AccessReconciliationRun, AccessReconciliationRunDynamicQueryDto>
{
    public AccessReconciliationRunsController(
        ICrudService<AccessReconciliationRun> service,
        IDynamicEntityQueryService<AccessReconciliationRun> dynamicQueries
    )
        : base(service, dynamicQueries)
    {
    }
}
