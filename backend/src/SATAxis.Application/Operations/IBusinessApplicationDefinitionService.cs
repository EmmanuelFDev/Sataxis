namespace SATAxis.Application.Operations;

public interface IBusinessApplicationDefinitionService
{
    Task<ApprovalPreviewDto> PreviewApprovalsAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        Guid requester, CancellationToken cancellationToken = default);

    Task<BusinessApplicationDefinitionSaveResult> SaveAsync(Guid? id,
        SaveBusinessApplicationDefinitionRequest request, CancellationToken cancellationToken = default);
}
