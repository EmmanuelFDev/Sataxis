using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/reports/runs")]
[ResourcePermission(ReportRunPermissions.Read)]
public sealed class ReportRunsController
    : DynamicEntityQueryController<ReportRun, ReportRunDynamicQueryDto>
{
    public ReportRunsController(
        ICrudService<ReportRun> crud,
        IDynamicEntityQueryService<ReportRun> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
