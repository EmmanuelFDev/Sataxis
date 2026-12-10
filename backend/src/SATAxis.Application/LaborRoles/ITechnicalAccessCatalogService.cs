using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public interface ITechnicalAccessCatalogService
{
    Task<TechnicalAccessTablePage> SearchTableAsync(bool roles, string? search,
        Guid? businessApplicationId, Guid? connectorId, int page, int pageSize,
        CancellationToken cancellationToken = default, bool includeInactive = true,
        string? sortBy = null, string? sortDir = null, string? status = null);

    Task<TechnicalAccessCatalogPage> SearchTechnicalRolesAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        bool includeInactive = false,
        string? sortBy = null,
        string? sortDir = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        Guid? receivingTechnicalRoleId = null,
        TechnicalAccessCatalogScope? scope = null
    );

    Task<TechnicalAccessCatalogPage> SearchTechnicalPermissionsAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        bool includeInactive = false,
        string? sortBy = null,
        string? sortDir = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        string? technicalAction = null,
        TechnicalAccessCatalogScope? scope = null
    );

    Task<IReadOnlyList<TechnicalAccessScopeOption>> GetScopesAsync(
        CancellationToken cancellationToken = default
    );
    Task<TechnicalAccessScope> ValidateApplicationConnectorCandidateScopeByInternalIdsAsync(
        long internalBusinessApplicationId,
        long internalConnectorId,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalAccessScope> ValidateScopeByInternalIdsAsync(
        long internalBusinessApplicationId,
        long internalConnectorId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalRolesByInternalIdsAsync(
        IReadOnlyCollection<long> internalIds,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalPermissionsByInternalIdsAsync(
        IReadOnlyCollection<long> internalIds,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalRolesByPublicIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool includeInactive = false
    );

    Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalPermissionsByPublicIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool includeInactive = false
    );

}
