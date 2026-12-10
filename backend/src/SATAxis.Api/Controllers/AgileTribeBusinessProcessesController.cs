using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/tribebusinessprocesses")]
[ResourcePermission(AgileTribePermissions.Read)]
public sealed class AgileTribeBusinessProcessesController
    : DynamicSearchController<AgileTribeBusinessProcess, AgileTribeBusinessProcessDynamicQueryDto>
{
    public AgileTribeBusinessProcessesController(
        IDynamicEntityQueryService<AgileTribeBusinessProcess> dynamicQueries
    ) : base(dynamicQueries) { }
}
