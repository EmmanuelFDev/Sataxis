using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/structureroletechnicalpermissions")]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
[ResourcePermission(AgileRolePermissions.Read)]
public sealed class AgileStructureRoleTechnicalPermissionsController : DynamicSearchController<AgileStructureRoleTechnicalPermission, AgileStructureRoleTechnicalPermissionDynamicQueryDto>
{
    public AgileStructureRoleTechnicalPermissionsController(
        IDynamicEntityQueryService<AgileStructureRoleTechnicalPermission> dynamicQueries
    ) : base(dynamicQueries) { }
}
