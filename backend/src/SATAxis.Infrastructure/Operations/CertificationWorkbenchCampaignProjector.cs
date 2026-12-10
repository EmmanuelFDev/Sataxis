using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchCampaignProjector
{
    internal static object CampaignEditSnapshot(
        CertificationCampaign campaign
    )
    {
        return new
        {
            campaign.PublicId,
            campaign.Code,
            campaign.CreationRequestId,
            campaign.Name,
            campaign.Description,
            campaign.Type,
            campaign.ScopeJson,
            campaign.Status,
            campaign.StartDate,
            campaign.Schedule,
            recurrence = CertificationWorkbenchRecurrenceProjector.RecurrenceSnapshot(campaign),
            campaign.CompanyId,
            campaign.OwnerPersonId,
            campaign.SourceCertificationCampaignId,
            campaign.VersionNumber,
            campaign.CreatedAt,
            campaign.UpdatedAt
        };
    }

    internal static object RunCampaignResponse(
        CertificationCampaign campaign
    )
    {
        return new
        {
            id = campaign.PublicId,
            campaign.Code,
            campaign.Name,
            campaign.Status,
            campaign.StartDate
        };
    }

    internal static object ScheduledCampaignResponse(
        CertificationCampaign campaign
    )
    {
        return new
        {
            id = campaign.PublicId,
            campaign.Code,
            campaign.Name,
            campaign.Status,
            campaign.StartDate,
            campaign.Schedule
        };
    }

    internal static object CampaignScopeResponse(
        ScopeResult scope
    )
    {
        return new
        {
            scope.Name,
            persons = scope.Persons.Count,
            accounts = scope.Accounts.Count,
            applications = scope.BusinessApplications.Count,
            connectors = scope.Connectors.Count
        };
    }
}
