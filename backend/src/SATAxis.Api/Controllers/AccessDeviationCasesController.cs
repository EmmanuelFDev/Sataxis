using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accessdeviationcases")]
[ResourcePermission(AccessDeviationPermissions.Read)]
public sealed class AccessDeviationCasesController
    : DynamicEntityQueryController<AccessDeviationCase, AccessDeviationCaseDynamicQueryDto>
{
    public AccessDeviationCasesController(
        ICrudService<AccessDeviationCase> crud,
        IDynamicEntityQueryService<AccessDeviationCase> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
