namespace SATAxis.Application.PersonFunctions;

public interface IPersonFunctionPolicyService
{
    Task<bool> GetAllowMultipleAsync(CancellationToken cancellationToken = default);
    Task<PersonFunctionPolicyPreview> PreviewExclusiveAsync(CancellationToken cancellationToken = default);
    Task<PersonFunctionPolicyPreview> PreviewDraftAsync(PersonFunctionDraftRequest request, CancellationToken cancellationToken = default);
}
