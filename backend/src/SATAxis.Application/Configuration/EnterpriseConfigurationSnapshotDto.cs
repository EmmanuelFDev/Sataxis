using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record EnterpriseConfigurationSnapshotDto(
    DateTimeOffset Utc,
    IReadOnlyDictionary<string, ConfigurationValueDto> Settings,
    WorkerRuntimeSettingsDto? Worker,
    ExternalDirectoryStatusDto ExternalDirectory,
    ProcessIdentityStatusDto ProcessIdentities,
    DemoDataStatusDto Demo
)
{
    public byte[] RowVersion { get; init; } = [];
    public SATAxis.Application.Operations.RecipientRetentionReviewReceipt? RecipientRetentionReview { get; init; }
}
