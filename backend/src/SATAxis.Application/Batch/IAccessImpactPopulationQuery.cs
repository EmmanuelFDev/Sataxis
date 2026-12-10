namespace SATAxis.Application.Batch;

/// <summary>
/// Consulta semántica utilizada por procesos batch para determinar la población
/// afectada por cambios de puestos y roles. El Worker no conoce persistencia.
/// </summary>
public interface IAccessImpactPopulationQuery
{
    Task<PositionImpactPopulation?> GetForPositionByInternalIdAsync(
        long internalPositionId,
        CancellationToken cancellationToken = default
    );

    Task<PositionImpactPopulation?> GetForPositionChangeByInternalIdAsync(
        long internalPositionId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForOrganizationUnitByInternalIdAsync(
        long internalOrganizationUnitId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForOrganizationUnitPositionByInternalIdAsync(
        long internalOrganizationUnitPositionId,
        CancellationToken cancellationToken = default
    );

    Task<RoleImpactPopulation?> GetForTechnicalRoleByInternalIdAsync(
        long internalTechnicalRoleId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<long>> GetForTechnicalPermissionCompositionByInternalIdsAsync(
        long internalTechnicalPermissionId,
        IReadOnlyCollection<long> internalTechnicalRoleIds,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForLaborRoleByInternalIdAsync(
        long internalLaborRoleId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForTechnicalPermissionByInternalIdAsync(
        long internalTechnicalPermissionId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForBusinessApplicationByInternalIdAsync(
        long internalBusinessApplicationId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForAgileRoleByInternalIdAsync(
        long internalAgileRoleId,
        CancellationToken cancellationToken = default
    );

    Task<AccessEntityImpactPopulation?> GetForAgileStructureByInternalIdAsync(
        string structureType,
        long internalStructureId,
        CancellationToken cancellationToken = default
    );

}
