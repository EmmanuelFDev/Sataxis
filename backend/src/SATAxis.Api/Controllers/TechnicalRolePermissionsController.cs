using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalrolepermissions")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
public sealed class TechnicalRolePermissionsController : DynamicSearchController<TechnicalRolePermission, TechnicalRolePermissionDynamicQueryDto>
{
    public TechnicalRolePermissionsController(
        IDynamicEntityQueryService<TechnicalRolePermission> dynamicQueries
    ) : base(dynamicQueries) { }
}
