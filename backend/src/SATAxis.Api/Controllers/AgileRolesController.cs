using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/roles")]
[ResourcePermission(AgileRolePermissions.Read)]
public sealed class AgileRolesController : DynamicEntityQueryController<AgileRole, AgileRoleDynamicQueryDto>
{
    public AgileRolesController(
        ICrudService<AgileRole> crud,
        IDynamicEntityQueryService<AgileRole> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
