using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/scheduledjobruns")]
[ResourcePermission(ScheduledJobPermissions.Read)]
public sealed class ScheduledJobRunsController
    : DynamicEntityQueryController<ScheduledJobRun, ScheduledJobRunDynamicQueryDto>
{
    public ScheduledJobRunsController(
        ICrudService<ScheduledJobRun> crud,
        IDynamicEntityQueryService<ScheduledJobRun> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
