using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectoroperationconfigurations")]
[ResourcePermission(ConnectorPermissions.Read)]
public sealed class ConnectorOperationConfigurationsController
    : DynamicSearchController<ConnectorOperationConfiguration, ConnectorOperationConfigurationDynamicQueryDto>
{
    public ConnectorOperationConfigurationsController(
        IDynamicEntityQueryService<ConnectorOperationConfiguration> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
