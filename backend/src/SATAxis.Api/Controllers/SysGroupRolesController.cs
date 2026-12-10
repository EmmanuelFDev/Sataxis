using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/sysgrouproles")]
[ResourcePermission(SysGroupPermissions.Read)]
public sealed class SysGroupRolesController : DynamicSearchController<SysGroupRole, SysGroupRoleDynamicQueryDto>
{
    public SysGroupRolesController(
        IDynamicEntityQueryService<SysGroupRole> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
