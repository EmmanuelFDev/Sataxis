using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accounttechnicalpermissionassignmentsources")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(AccessOperationPermissions.ReadEvidence)]
public sealed class AccountTechnicalPermissionAssignmentSourcesController : DynamicSearchController<AccountTechnicalPermissionAssignmentSource, AccountTechnicalPermissionAssignmentSourceDynamicQueryDto>
{
    public AccountTechnicalPermissionAssignmentSourcesController(
        IDynamicEntityQueryService<AccountTechnicalPermissionAssignmentSource> dynamicQueries
    ) : base(dynamicQueries) { }
}
