using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/securitymatrixversions")]
[ResourcePermission(SecurityMatrixPermissions.Read)]
public sealed class SecurityMatrixVersionsController : DynamicEntityQueryController<SecurityMatrixVersion, SecurityMatrixVersionDynamicQueryDto>
{
    private readonly ICrudService<SecurityMatrixVersion> _crud;
    private readonly IMatrixPublicBoundaryService _boundary;

    public SecurityMatrixVersionsController(
        ICrudService<SecurityMatrixVersion> crud,
        IMatrixPublicBoundaryService boundary,
        IDynamicEntityQueryService<SecurityMatrixVersion> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
        _crud = crud;
        _boundary = boundary;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<SecurityMatrixVersionResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), cancellationToken);
        var items = await _boundary.ToVersionResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<SecurityMatrixVersionResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SecurityMatrixVersionResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await _crud.GetByPublicIdAsync(id, cancellationToken);
        return entity is null ? NotFound() : Ok(await _boundary.ToVersionResponseAsync(entity, cancellationToken));
    }

}
