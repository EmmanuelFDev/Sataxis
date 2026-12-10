using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/workercontrolcommands")]
[ResourcePermission(WorkerPermissions.Read)]
[ResourcePermission(WorkerPermissions.ReadSettings)]
public sealed class WorkerControlCommandsController
    : DynamicSearchController<WorkerControlCommand, WorkerControlCommandDynamicQueryDto>
{
    public WorkerControlCommandsController(
        IDynamicEntityQueryService<WorkerControlCommand> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
