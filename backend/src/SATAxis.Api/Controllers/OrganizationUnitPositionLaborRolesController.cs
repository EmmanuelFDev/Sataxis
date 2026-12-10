using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/organizationunitpositionlaborroles")]
[ResourcePermission(OrganizationUnitPermissions.Read)]
public sealed class OrganizationUnitPositionLaborRolesController
    : DynamicSearchController<OrganizationUnitPositionLaborRole, OrganizationUnitPositionLaborRoleDynamicQueryDto>
{
    public OrganizationUnitPositionLaborRolesController(
        IDynamicEntityQueryService<OrganizationUnitPositionLaborRole> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
