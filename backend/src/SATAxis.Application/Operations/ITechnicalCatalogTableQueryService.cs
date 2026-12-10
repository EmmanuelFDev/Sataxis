using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface ITechnicalCatalogTableQueryService
{
    Task<TechnicalCatalogListPage> ListAsync(bool connections, PagedRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GovernedEntityStateDto>> StatesAsync(bool connections, IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default);
}

// Contrato de listado: no transporta configuración, comandos ni credenciales.
public sealed record TechnicalCatalogListItem(
    Guid Id, string RowVersion, string Code, string Name, string Type, string Description, string Status,
    Guid? TechnicalPlatformId, string TechnicalPlatformCode, string TechnicalPlatformName,
    Guid? TechnicalConnectionId, string TechnicalConnectionCode, string TechnicalConnectionName,
    int? ConnectorCount, string Environment, bool CreationPending, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt,
    bool UsedForAuthentication, bool AuthenticationEnabled, bool DeletionPending, Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations, IReadOnlyList<GovernedOperationSummaryDto> PendingOperations);

public sealed record TechnicalCatalogListPage(
    IReadOnlyList<TechnicalCatalogListItem> Items, int Total, int Page, int PageSize, int TotalCount);
