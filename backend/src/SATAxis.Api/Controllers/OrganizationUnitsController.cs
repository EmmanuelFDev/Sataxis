using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/organizationunits")]
[ResourcePermission(OrganizationUnitPermissions.Read)]
public sealed class OrganizationUnitsController : DynamicEntityQueryController<OrganizationUnit, OrganizationUnitDynamicQueryDto>
{
    private readonly IOrganizationDirectoryQueryService _directory;
    private readonly IFormalOrganizationLifecycleService _lifecycle;

    public OrganizationUnitsController(
        IOrganizationDirectoryQueryService directory,
        IFormalOrganizationLifecycleService lifecycle,
        ICrudService<OrganizationUnit> crud,
        IDynamicEntityQueryService<OrganizationUnit> dynamicQueries
    ) : base(crud, dynamicQueries)
    {
        _directory = directory;
        _lifecycle = lifecycle;
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var hasPagingOrSearch = Request.Query.ContainsKey("page") ||
                                Request.Query.ContainsKey("pageSize") ||
                                Request.Query.ContainsKey("search") ||
                                Request.Query.ContainsKey("sortBy") ||
                                Request.Query.ContainsKey("sortDir");

        if (!hasPagingOrSearch)
        {
            return Ok(await _directory.GetUnitsAsync(cancellationToken: cancellationToken));
        }

        var result = await _directory.SearchUnitsAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir),
            cancellationToken);

        return Ok(result);
    }

    [HttpGet("lazy/structure")]
    public async Task<IActionResult> LazyStructure(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _directory.GetRootCompaniesAsync(cancellationToken));
    }

    [HttpGet("lazy/{type}/{id}/detail")]
    public async Task<IActionResult> Detail(
        string type,
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _directory.ResolveScopeAsync(type, id, cancellationToken) ?? new OrganizationScopeSummary(id, type, "Sin datos", false));
    }

    [HttpGet("lazy/{type}/{id}/sections/{section}")]
    public IActionResult Section(
        string type,
        Guid id,
        string section,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50
    )
    {
        return Ok(new { items = Array.Empty<object>(), total = 0, page, pageSize, section, type, id });
    }

    [HttpGet("tree")]
    public Task<IActionResult> Tree(
        CancellationToken cancellationToken
    )
    {
        return LazyStructure(cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(OrganizationUnitPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _lifecycle.DeleteOrganizationUnitAsync(id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
