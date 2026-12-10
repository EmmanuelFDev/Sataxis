using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/sysusergroups")]
[ResourcePermission(SysUserPermissions.Read)]
public sealed class SysUserGroupsController : DynamicSearchController<SysUserGroup, SysUserGroupDynamicQueryDto>
{
    public SysUserGroupsController(
        IDynamicEntityQueryService<SysUserGroup> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
