namespace SATAxis.Application.AccountDiscovery;

public interface IAccountPolicyService
{
    Task<AccountPolicyView> ReadAsync(Guid? connectorId, CancellationToken cancellationToken = default);
    Task<AccountPolicyPreview> PreviewAsync(AccountPolicyPreviewRequest request, CancellationToken cancellationToken = default);
}
