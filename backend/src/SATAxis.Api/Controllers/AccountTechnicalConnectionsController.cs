using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accounttechnicalconnections")]
[ResourcePermission(AccountPermissions.Read)]
public sealed class AccountTechnicalConnectionsController : DynamicSearchController<AccountTechnicalConnection, AccountTechnicalConnectionDynamicQueryDto>
{
    public AccountTechnicalConnectionsController(
        IDynamicEntityQueryService<AccountTechnicalConnection> dynamicQueries
    ) : base(dynamicQueries) { }
}
