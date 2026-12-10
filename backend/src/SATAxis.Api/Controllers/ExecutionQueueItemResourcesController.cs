using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/executionqueueitemresources")]
[ResourcePermission(WorkerPermissions.Read)]
public sealed class ExecutionQueueItemResourcesController
    : DynamicSearchController<ExecutionQueueItemResource, ExecutionQueueItemResourceDynamicQueryDto>
{
    public ExecutionQueueItemResourcesController(
        IDynamicEntityQueryService<ExecutionQueueItemResource> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
