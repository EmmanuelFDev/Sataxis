using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/laborroletechnicalrolerequirements")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(LaborRolePermissions.Read)]
public sealed class LaborRoleTechnicalRoleRequirementsController : DynamicSearchController<LaborRoleTechnicalRoleRequirement, LaborRoleTechnicalRoleRequirementDynamicQueryDto>
{
    public LaborRoleTechnicalRoleRequirementsController(
        IDynamicEntityQueryService<LaborRoleTechnicalRoleRequirement> dynamicQueries
    ) : base(dynamicQueries) { }
}
