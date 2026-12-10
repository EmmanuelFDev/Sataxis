using SATAxis.Application.Certification;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignEditorReferenceLoader
{
    private readonly IApplicationDataSession _db;
    private readonly ICertificationScopeResolver _scopeResolver;

    public CertificationWorkbenchCampaignEditorReferenceLoader(
        IApplicationDataSession db,
        ICertificationScopeResolver scopeResolver
    )
    {
        _db = db;
        _scopeResolver = scopeResolver;
    }

    public async Task<CertificationWorkbenchCampaignEditorReferences> LoadAsync(
        CertificationCampaign campaign,
        CancellationToken cancellationToken
    )
    {
        var ownerPublicId = campaign.OwnerPersonId.HasValue
            ? await _db.QueryAll<Person>()
                .Where(x => x.Id == campaign.OwnerPersonId.Value && !x.IsDeleted)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var owner = ownerPublicId.HasValue
            ? (
                await _scopeResolver.GetOptionsByIdsAsync(
                    "Person",
                    [ownerPublicId.Value],
                    cancellationToken
                )
            ).FirstOrDefault()
            : null;
        var companyPublicId = campaign.CompanyId.HasValue
            ? await _db.QueryAll<Company>()
                .Where(x => x.Id == campaign.CompanyId.Value && !x.IsDeleted)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var sourceCampaignPublicId = campaign.SourceCertificationCampaignId.HasValue
            ? await _db.QueryAll<CertificationCampaign>()
                .Where(x => x.Id == campaign.SourceCertificationCampaignId.Value && !x.IsDeleted)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        return new CertificationWorkbenchCampaignEditorReferences(
            ownerPublicId,
            owner,
            companyPublicId,
            sourceCampaignPublicId
        );
    }
}
