using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public interface IAgileEnterpriseService
{
    Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchOrganizationAssignmentsAsync(
        SATAxis.Application.Operations.OrganizationCatalogTableRequest request,
        CancellationToken cancellationToken = default);

    Task<UseCaseResponse> PreviewAssignmentValidityAccountsAsync(Guid id, AgileAssignmentPlanRequest request,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite consultar Cuentas para una corrección de vigencia Agile.");

    Task<UseCaseResponse> PlanAssignmentAsync(Guid id, string operation,
        AgileAssignmentPlanRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> ApplyAssignmentPlanAsync(long assignmentId, long queueId,
        CancellationToken cancellationToken = default);
    Task<PagedResult<AgileStructureListItem>> SearchStructuresAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        Guid? businessProcessId = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        Guid? tribeId = null,
        string? validityBucket = null
    );

    Task<AgileStructureModel?> GetStructureAsync(
        string kind,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<AgileStructureModel> SaveStructureAsync(
        string kind,
        Guid? id,
        SaveAgileStructureRequest request,
        CancellationToken cancellationToken = default
    );

    Task DeleteStructureAsync(
        string kind,
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    );

    Task<AgileTransverseOverview> GetOverviewAsync(
        string? search,
        CancellationToken cancellationToken = default,
        string? status = null,
        int page = 1,
        int pageSize = 10,
        string? kind = null,
        string? sortBy = null,
        string? sortDir = null
    );

    Task<PagedResult<AgileRoleCatalogItem>> SearchRolesAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null
    );

    Task<long?> ResolveAgileRoleInternalIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<GovernedEntityStateDto?> GetAgileRoleOperationStateAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<AgileRoleModelReadModel> SaveRoleModelAsync(
        Guid? id,
        SaveAgileRoleModelRequest request,
        CancellationToken cancellationToken = default
    );

    Task DeleteRoleModelAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<AgileStructureRoleConfigurationItem>> SearchStructureRoleConfigurationsAsync(
        string? structureType,
        Guid? structureId,
        Guid? agileRoleId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        string? status = null,
        Guid? configurationId = null
    );

    Task<AgileStructureRoleConfigurationItem> AddStructureRoleConfigurationAsync(
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AgileStructureRoleConfigurationItem> UpdateStructureRoleConfigurationAsync(
        Guid id,
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken = default
    );

    Task RemoveStructureRoleConfigurationAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default,
        string? rowVersion = null
    );

    Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchPersonAgileRoleAssignmentsAsync(
        Guid? personId,
        string? structureType,
        Guid? structureId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        Guid? agileRoleId = null
    );

    Task<PersonAgileAssignmentTablePage> SearchPersonAgileRoleAssignmentsTableAsync(
        PersonAgileAssignmentTableRequest request, CancellationToken ct = default);

    Task ValidatePersonAgileRoleAssignmentAvailabilityAsync(
        SavePersonAgileRoleAssignmentRequest request, CancellationToken ct = default);

    Task<(AgileValidityPeriod? EffectiveValidity, bool StructureInactive)> GetAssignmentContextValidityAsync(string structureType, Guid structureId, Guid agileRoleId,
        CancellationToken ct = default);

    Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> PreviewAgileAssignmentAccountsAsync(
        SavePersonAgileRoleAssignmentRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite consultar Cuentas para una asignación Agile.");

    Task<PersonAgileRoleAssignmentItem> CreatePersonAgileRoleAssignmentAsync(
        SavePersonAgileRoleAssignmentRequest request,
        CancellationToken cancellationToken = default
    );

    Task RemovePersonAgileRoleAssignmentAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default,
        string? rowVersion = null
    );

    Task<long?> ResolvePersonAgileRoleAssignmentInternalIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

}
