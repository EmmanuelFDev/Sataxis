using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ICertificationService
{
    Task<IReadOnlyList<CertificationItem>> GetItemsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CertificationCampaignEvent>> GetCampaignEventsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    );

    Task<CertificationItem?> GetItemAsync(
        Guid itemId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<CertificationItemPublicResponse>> GetPublicItemsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<IReadOnlyList<CertificationCampaignEventPublicResponse>> GetPublicCampaignEventsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
    Task<CertificationItemPublicResponse?> GetPublicItemAsync(
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        throw new NotSupportedException();
    }
}
