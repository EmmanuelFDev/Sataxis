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
[Route("api/matriximportbatches")]
[ResourcePermission(MatrixImportPermissions.Read)]
public sealed class MatrixImportBatchesController
    : DynamicEntityQueryController<MatrixImportBatch, MatrixImportBatchDynamicQueryDto>
{
    public MatrixImportBatchesController(
        ICrudService<MatrixImportBatch> crud,
        IDynamicEntityQueryService<MatrixImportBatch> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
