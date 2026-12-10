using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Única entrada pública de mutación de CM y PA; congela el gobierno antes de modificarlo.</summary>
public interface IGovernancePolicyModelService
{
    Task<UseCaseResponse> ReadApprovalStructureLocksAsync(Guid policyId, bool access, CancellationToken ct = default);
    Task<UseCaseResponse> PreviewCatalogApprovalAsync(CatalogApprovalPreviewRequest request, Guid requesterId, CancellationToken ct);
    Task<UseCaseResponse> CreateActionAsync(SaveActionGovernancePolicyRequest request, CancellationToken ct = default);
    Task<UseCaseResponse> UpdateActionAsync(Guid id, PutActionGovernancePolicyRequest request, CancellationToken ct = default);
    Task<UseCaseResponse> PatchActionAsync(Guid id, JsonElement payload, CancellationToken ct = default);
    Task<UseCaseResponse> CreateAccessAsync(SaveAccessGovernancePolicyRequest request, CancellationToken ct = default);
    Task<UseCaseResponse> UpdateAccessAsync(Guid id, PutAccessGovernancePolicyRequest request, CancellationToken ct = default);
    Task<UseCaseResponse> PatchAccessAsync(Guid id, JsonElement payload, CancellationToken ct = default);
    Task<UseCaseResponse> DeleteAsync(string entityType, Guid id, string? operationReason, CancellationToken ct = default);
    Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken ct = default);
}
