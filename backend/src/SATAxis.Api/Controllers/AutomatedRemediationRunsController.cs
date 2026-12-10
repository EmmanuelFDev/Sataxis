using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/automatedremediationruns")]
[ResourcePermission(AccessOperationPermissions.ReadHistory)]
public sealed class AutomatedRemediationRunsController
    : DynamicEntityQueryController<AutomatedRemediationRun, AutomatedRemediationRunDynamicQueryDto>
{
    public AutomatedRemediationRunsController(
        ICrudService<AutomatedRemediationRun> crud,
        IDynamicEntityQueryService<AutomatedRemediationRun> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
