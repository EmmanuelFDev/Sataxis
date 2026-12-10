using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignSchedulingScopeValidator
{
    private readonly CertificationWorkbenchScopeBuilder _scopeBuilder;
    private readonly CertificationWorkbenchCampaignOwnerService _campaignOwnerService;

    internal CertificationWorkbenchCampaignSchedulingScopeValidator(
        CertificationWorkbenchScopeBuilder scopeBuilder,
        CertificationWorkbenchCampaignOwnerService campaignOwnerService
    )
    {
        _scopeBuilder = scopeBuilder;
        _campaignOwnerService = campaignOwnerService;
    }

    internal async Task<CertificationWorkbenchCampaignScopeValidation> ValidateAsync(
        CertificationCampaign campaign,
        string missingConnectorMessage,
        CancellationToken cancellationToken
    )
    {
        using var storedDocument = JsonDocument.Parse(campaign.ScopeJson);
        var scope = await _scopeBuilder.BuildAsync(
            storedDocument.RootElement,
            cancellationToken
        );
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return new CertificationWorkbenchCampaignScopeValidation(
                null,
                UseCaseResponse.BadRequest(validationError)
            );
        }

        if (scope.Connectors.Count == 0)
        {
            return new CertificationWorkbenchCampaignScopeValidation(
                null,
                UseCaseResponse.BadRequest(missingConnectorMessage)
            );
        }

        var ownerValidationError = await _campaignOwnerService.ValidateOwnerPersonAsync(
            campaign.OwnerPersonId,
            requireActiveSysUser: true,
            cancellationToken
        );
        if (ownerValidationError is not null)
        {
            return new CertificationWorkbenchCampaignScopeValidation(
                null,
                UseCaseResponse.BadRequest(ownerValidationError)
            );
        }

        return new CertificationWorkbenchCampaignScopeValidation(
            scope,
            null
        );
    }
}
