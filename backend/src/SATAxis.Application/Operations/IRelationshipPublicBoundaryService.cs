using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IRelationshipPublicBoundaryService
{
    Task<IReadOnlyList<OrganizationUnitPositionResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitPosition> entities,
        CancellationToken cancellationToken = default
    );

    Task<OrganizationUnitPositionResponse> ToResponseAsync(
        OrganizationUnitPosition entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<PositionResponse>> ToResponsesAsync(
        IReadOnlyCollection<Position> entities,
        CancellationToken cancellationToken = default
    );

    Task<PositionResponse> ToResponseAsync(
        Position entity,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<CostCenter>> ResolveAsync(
        SaveCostCenterRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CostCenterResponse>> ToResponsesAsync(
        IReadOnlyCollection<CostCenter> entities,
        CancellationToken cancellationToken = default
    );

    Task<CostCenterResponse> ToResponseAsync(
        CostCenter entity,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<TechnicalAccessResource>> ResolveAsync(
        SaveTechnicalAccessResourceRequest request,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<TechnicalAccessResource>> ResolveTechnicalAccessResourceAsync(
        SaveTechnicalAccessResourceRequest request,
        Guid? currentId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalAccessResourceResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalAccessResource> entities,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalAccessResourceResponse> ToResponseAsync(
        TechnicalAccessResource entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<PersonAdditionalLaborRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<PersonAdditionalLaborRoleAssignment> entities,
        CancellationToken cancellationToken = default
    );

    Task<PersonAdditionalLaborRoleAssignmentResponse> ToResponseAsync(
        PersonAdditionalLaborRoleAssignment entity,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<PositionLaborRole>> ResolveAsync(
        SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<PositionLaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<PositionLaborRole> entities,
        CancellationToken cancellationToken = default
    );

    Task<PositionLaborRoleResponse> ToResponseAsync(
        PositionLaborRole entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<LaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<LaborRole> entities,
        CancellationToken cancellationToken = default
    );

    Task<LaborRoleResponse> ToResponseAsync(
        LaborRole entity,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<OrganizationUnitType>> ResolveAsync(
        SaveOrganizationUnitTypeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<OrganizationUnitTypeResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitType> entities,
        CancellationToken cancellationToken = default
    );

    Task<OrganizationUnitTypeResponse> ToResponseAsync(
        OrganizationUnitType entity,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<BusinessProcess>> ResolveAsync(
        SaveBusinessProcessRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<BusinessProcessResponse>> ToResponsesAsync(
        IReadOnlyCollection<BusinessProcess> entities,
        CancellationToken cancellationToken = default
    );

    Task<BusinessProcessResponse> ToResponseAsync(
        BusinessProcess entity,
        CancellationToken cancellationToken = default
    );

}
