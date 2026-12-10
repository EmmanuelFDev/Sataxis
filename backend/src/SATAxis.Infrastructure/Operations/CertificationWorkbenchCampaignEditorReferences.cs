using SATAxis.Application.Lookups;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignEditorReferences(
    Guid? OwnerPublicId,
    EnterpriseLookupItem? Owner,
    Guid? CompanyPublicId,
    Guid? SourceCampaignPublicId
);
