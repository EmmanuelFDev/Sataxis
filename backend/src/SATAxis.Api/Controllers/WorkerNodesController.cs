using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/workernodes")]
[ResourcePermission(WorkerPermissions.Read)]
[ResourcePermission(WorkerPermissions.ReadSettings)]
public sealed class WorkerNodesController
    : DynamicSearchController<WorkerNode, WorkerNodeDynamicQueryDto>
{
    public WorkerNodesController(
        IDynamicEntityQueryService<WorkerNode> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
