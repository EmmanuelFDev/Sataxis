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
[Route("api/matrixtemplatefields")]
[ResourcePermission(MatrixTemplatePermissions.Read)]
public sealed class MatrixTemplateFieldsController
    : DynamicSearchController<MatrixTemplateField, MatrixTemplateFieldDynamicQueryDto>
{
    public MatrixTemplateFieldsController(
        IDynamicEntityQueryService<MatrixTemplateField> dynamicQueries
    )
        : base(dynamicQueries)
    {
    }
}
