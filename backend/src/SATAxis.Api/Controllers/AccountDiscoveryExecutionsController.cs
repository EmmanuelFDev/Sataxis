using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accountdiscoveryexecutions")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(AccountPermissions.ReadDiscovery)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class AccountDiscoveryExecutionsController
    : DynamicEntityQueryController<AccountDiscoveryExecution, AccountDiscoveryExecutionDynamicQueryDto>
{
    public AccountDiscoveryExecutionsController(
        ICrudService<AccountDiscoveryExecution> crud,
        IDynamicEntityQueryService<AccountDiscoveryExecution> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
