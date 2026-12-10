using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/systemparameters")]
[ResourcePermission(ConfigurationPermissions.Read)]
public sealed class SystemParametersController
    : DynamicSearchController<SystemParameter, SystemParameterDynamicQueryDto>
{
    public SystemParametersController(
        IDynamicEntityQueryService<SystemParameter> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
