using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectorrawsnapshots")]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
[ResourcePermission(ConnectorPermissions.ReadRawSnapshots)]
public sealed class ConnectorRawSnapshotsController
    : DynamicSearchController<ConnectorRawSnapshot, ConnectorRawSnapshotDynamicQueryDto>
{
    public ConnectorRawSnapshotsController(
        IDynamicEntityQueryService<ConnectorRawSnapshot> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
