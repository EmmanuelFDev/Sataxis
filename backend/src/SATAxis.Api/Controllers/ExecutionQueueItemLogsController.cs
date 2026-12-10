using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/executionqueueitemlogs")]
[ResourcePermission(WorkerPermissions.Read)]
[ResourcePermission(WorkerPermissions.ReadLogs)]
public sealed class ExecutionQueueItemLogsController
    : DynamicSearchController<ExecutionQueueItemLog, ExecutionQueueItemLogDynamicQueryDto>
{
    public ExecutionQueueItemLogsController(
        IDynamicEntityQueryService<ExecutionQueueItemLog> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
