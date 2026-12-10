using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/sysuserroles")]
[ResourcePermission(SysUserPermissions.Read)]
public sealed class SysUserRolesController : DynamicSearchController<SysUserRole, SysUserRoleDynamicQueryDto>
{
    public SysUserRolesController(
        IDynamicEntityQueryService<SysUserRole> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
