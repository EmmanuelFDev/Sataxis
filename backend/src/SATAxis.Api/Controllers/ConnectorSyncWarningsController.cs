using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectorsyncwarnings")]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class ConnectorSyncWarningsController
    : DynamicSearchController<ConnectorSyncWarning, ConnectorSyncWarningDynamicQueryDto>
{
    public ConnectorSyncWarningsController(
        IDynamicEntityQueryService<ConnectorSyncWarning> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
