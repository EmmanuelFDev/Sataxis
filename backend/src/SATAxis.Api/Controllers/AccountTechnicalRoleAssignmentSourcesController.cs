using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accounttechnicalroleassignmentsources")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(AccessOperationPermissions.ReadEvidence)]
public sealed class AccountTechnicalRoleAssignmentSourcesController : DynamicSearchController<AccountTechnicalRoleAssignmentSource, AccountTechnicalRoleAssignmentSourceDynamicQueryDto>
{
    public AccountTechnicalRoleAssignmentSourcesController(
        IDynamicEntityQueryService<AccountTechnicalRoleAssignmentSource> dynamicQueries
    ) : base(dynamicQueries) { }
}
