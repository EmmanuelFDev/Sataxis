namespace SATAxis.Application.Configuration;

public interface IEnterpriseConfigurationService
{
    SATAxis.Application.Notifications.EmailTemplatePreviewResult PreviewMail(SATAxis.Application.Notifications.EmailTemplatePreviewRequest request);
    Task<IReadOnlyList<ExternalDirectoryConnectionOptionDto>> GetExternalDirectoryConnectionsAsync(CancellationToken cancellationToken = default);
    Task<EnterpriseConfigurationSnapshotDto> GetSnapshotAsync(
        CancellationToken cancellationToken = default
    );
    Task<EnterpriseConfigurationSnapshotDto> UpdateAsync(
        UpdateEnterpriseConfigurationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ExternalDirectoryTestResultDto> TestExternalDirectoryAsync(
        ExternalDirectoryTestRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ConfigurationActionResultDto> TestMailAsync(
        MailTestRequest request,
        CancellationToken cancellationToken = default
    );

}
