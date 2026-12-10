using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectorrunlogs")]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class ConnectorRunLogsController
    : DynamicSearchController<ConnectorRunLog, ConnectorRunLogDynamicQueryDto>
{
    public ConnectorRunLogsController(
        IDynamicEntityQueryService<ConnectorRunLog> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
