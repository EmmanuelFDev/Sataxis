using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/businessapplicationbusinessprocesses")]
[ResourcePermission(BusinessApplicationPermissions.Read)]
public sealed class BusinessApplicationBusinessProcessesController
    : DynamicSearchController<BusinessApplicationBusinessProcess, BusinessApplicationBusinessProcessDynamicQueryDto>
{
    public BusinessApplicationBusinessProcessesController(
        IDynamicEntityQueryService<BusinessApplicationBusinessProcess> dynamicQueries
    ) : base(dynamicQueries) { }
}
