using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accountdiscoveryobservations")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(AccountPermissions.ReadDiscovery)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class AccountDiscoveryObservationsController
    : DynamicEntityQueryController<AccountDiscoveryObservation, AccountDiscoveryObservationDynamicQueryDto>
{
    public AccountDiscoveryObservationsController(
        ICrudService<AccountDiscoveryObservation> crud,
        IDynamicEntityQueryService<AccountDiscoveryObservation> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
