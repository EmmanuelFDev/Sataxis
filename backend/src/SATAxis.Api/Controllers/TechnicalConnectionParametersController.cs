using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalconnectionparameters")]
[ResourcePermission(TechnicalConnectionPermissions.Read)]
public sealed class TechnicalConnectionParametersController
    : DynamicSearchController<TechnicalConnectionParameter, TechnicalConnectionParameterDynamicQueryDto>
{
    public TechnicalConnectionParametersController(
        IDynamicEntityQueryService<TechnicalConnectionParameter> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
