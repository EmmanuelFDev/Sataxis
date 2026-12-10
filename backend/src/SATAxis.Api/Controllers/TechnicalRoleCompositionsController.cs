using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalrolecompositions")]
[ResourcePermission(TechnicalRolePermissions.Read)]
public sealed class TechnicalRoleCompositionsController : DynamicSearchController<TechnicalRoleComposition, TechnicalRoleCompositionDynamicQueryDto>
{
    public TechnicalRoleCompositionsController(
        IDynamicEntityQueryService<TechnicalRoleComposition> dynamicQueries
    ) : base(dynamicQueries) { }
}
