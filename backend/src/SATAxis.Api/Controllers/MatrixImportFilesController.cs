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
[Route("api/matriximportfiles")]
[ResourcePermission(MatrixImportPermissions.Read)]
[ResourcePermission(MatrixImportPermissions.DownloadSource)]
public sealed class MatrixImportFilesController
    : DynamicSearchController<MatrixImportFile, MatrixImportFileDynamicQueryDto>
{
    public MatrixImportFilesController(
        IDynamicEntityQueryService<MatrixImportFile> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
