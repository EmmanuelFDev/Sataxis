using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalroleoperations")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(TechnicalRolePermissions.ConfigureOperations)]
public sealed class TechnicalRoleOperationsController : DynamicSearchController<TechnicalRoleOperation, TechnicalRoleOperationDynamicQueryDto>
{
    public TechnicalRoleOperationsController(
        IDynamicEntityQueryService<TechnicalRoleOperation> dynamicQueries
    ) : base(dynamicQueries) { }
}
