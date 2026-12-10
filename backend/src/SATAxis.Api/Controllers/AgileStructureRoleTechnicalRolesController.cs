using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/structureroletechnicalroles")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(AgileRolePermissions.Read)]
public sealed class AgileStructureRoleTechnicalRolesController : DynamicSearchController<AgileStructureRoleTechnicalRole, AgileStructureRoleTechnicalRoleDynamicQueryDto>
{
    public AgileStructureRoleTechnicalRolesController(
        IDynamicEntityQueryService<AgileStructureRoleTechnicalRole> dynamicQueries
    ) : base(dynamicQueries) { }
}
