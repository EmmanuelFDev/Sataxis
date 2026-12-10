using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/matriximportwarnings")]
[ResourcePermission(MatrixImportPermissions.Read)]
public sealed class MatrixImportWarningsController
    : DynamicSearchController<MatrixImportWarning, MatrixImportWarningDynamicQueryDto>
{
    public MatrixImportWarningsController(
        IDynamicEntityQueryService<MatrixImportWarning> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
