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
[Route("api/matriximportcommits")]
[ResourcePermission(MatrixImportPermissions.Read)]
public sealed class MatrixImportCommitsController
    : DynamicSearchController<MatrixImportCommit, MatrixImportCommitDynamicQueryDto>
{
    public MatrixImportCommitsController(
        IDynamicEntityQueryService<MatrixImportCommit> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
