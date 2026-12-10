using Microsoft.AspNetCore.Authorization;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController, Route("api"), Authorize]
public sealed class TechnicalCatalogTablesController(ITechnicalCatalogTableQueryService tables) : ControllerBase
{
    [HttpPost("connectors/states")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public Task<IReadOnlyList<GovernedEntityStateDto>> ConnectorStates([FromBody] IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        => tables.StatesAsync(false, ids, cancellationToken);

    [HttpPost("technicalconnections/states")]
    [ResourcePermission(TechnicalConnectionPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public Task<IReadOnlyList<GovernedEntityStateDto>> ConnectionStates([FromBody] IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        => tables.StatesAsync(true, ids, cancellationToken);

    [HttpGet("connectors/table")]
    [ResourcePermission(ConnectorPermissions.Read)]
    public Task<TechnicalCatalogListPage> Connectors(int page = 1, int pageSize = 50, string? search = null,
        string? status = null, string? sortBy = null, string? sortDir = null, Guid? technicalPlatformId = null,
        Guid? technicalConnectionId = null, CancellationToken cancellationToken = default)
        => tables.ListAsync(false, BuildRequest(page, pageSize, search, status, sortBy, sortDir, technicalPlatformId, technicalConnectionId), cancellationToken);

    [HttpGet("technicalconnections/table")]
    [ResourcePermission(TechnicalConnectionPermissions.Read)]
    public Task<TechnicalCatalogListPage> Connections(int page = 1, int pageSize = 50, string? search = null,
        string? status = null, string? sortBy = null, string? sortDir = null, Guid? technicalPlatformId = null,
        CancellationToken cancellationToken = default)
        => tables.ListAsync(true, BuildRequest(page, pageSize, search, status, sortBy, sortDir, technicalPlatformId, null), cancellationToken);

    private static PagedRequest BuildRequest(int page, int size, string? search, string? status, string? sort, string? direction, Guid? platform, Guid? connection)
    {
        var filters = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(status)) filters["status"] = status;
        if (platform.HasValue) filters["technicalPlatformId"] = platform.Value.ToString();
        if (connection.HasValue) filters["technicalConnectionId"] = connection.Value.ToString();
        return new(page, size, search, sort, direction, filters);
    }
}
