using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalpermissionoperations")]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
[ResourcePermission(TechnicalPermissionPermissions.ConfigureOperations)]
public sealed class TechnicalPermissionOperationsController : DynamicSearchController<TechnicalPermissionOperation, TechnicalPermissionOperationDynamicQueryDto>
{
    public TechnicalPermissionOperationsController(
        IDynamicEntityQueryService<TechnicalPermissionOperation> dynamicQueries
    ) : base(dynamicQueries) { }
}
