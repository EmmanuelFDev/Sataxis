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
[Route("api/matriximportchanges")]
[ResourcePermission(MatrixImportPermissions.Read)]
public sealed class MatrixImportChangesController
    : DynamicSearchController<MatrixImportChange, MatrixImportChangeDynamicQueryDto>
{
    public MatrixImportChangesController(
        IDynamicEntityQueryService<MatrixImportChange> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
