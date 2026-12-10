using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/detectedaccounts")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class DetectedAccountsController
    : DynamicSearchController<DetectedAccount, DetectedAccountDynamicQueryDto>
{
    public DetectedAccountsController(
        IDynamicEntityQueryService<DetectedAccount> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
