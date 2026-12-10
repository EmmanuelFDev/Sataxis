using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accountownershipresolutions")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(AccountPermissions.ReadDiscovery)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class AccountOwnershipResolutionsController
    : DynamicEntityQueryController<AccountOwnershipResolution, AccountOwnershipResolutionDynamicQueryDto>
{
    public AccountOwnershipResolutionsController(
        ICrudService<AccountOwnershipResolution> crud,
        IDynamicEntityQueryService<AccountOwnershipResolution> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
