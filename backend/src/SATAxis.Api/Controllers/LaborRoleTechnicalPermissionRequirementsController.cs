using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/laborroletechnicalpermissionrequirements")]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
[ResourcePermission(LaborRolePermissions.Read)]
public sealed class LaborRoleTechnicalPermissionRequirementsController : DynamicSearchController<LaborRoleTechnicalPermissionRequirement, LaborRoleTechnicalPermissionRequirementDynamicQueryDto>
{
    public LaborRoleTechnicalPermissionRequirementsController(
        IDynamicEntityQueryService<LaborRoleTechnicalPermissionRequirement> dynamicQueries
    ) : base(dynamicQueries) { }
}
