using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRecurrenceProjector
{
    internal static object RecurrenceSnapshot(
        CertificationCampaign campaign
    )
    {
        return new
        {
            campaign.RecurrenceFrequency,
            campaign.RecurrenceWeekDay,
            campaign.RecurrenceDayMode,
            campaign.RecurrenceDayOfMonth,
            campaign.RecurrenceWeekOrdinal,
            campaign.RecurrenceMonthInterval,
            campaign.RecurrenceMonth,
            campaign.RecurrenceStartLocal,
            campaign.RecurrenceEndLocalDate,
            campaign.RecurrenceMaxOccurrences,
            campaign.RecurrenceRevision,
            campaign.RecurrenceGeneratedOccurrences,
            campaign.RecurrenceStatus,
            campaign.NextOccurrenceAt,
            cronExpression = campaign.Schedule,
            scheduleDescription = string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency)
                ? null
                : CertificationRecurrenceSchedule.Describe(
                    CertificationWorkbenchRecurrenceDefinitionFactory.FromCampaign(campaign)
                )
        };
    }

    internal static object RecurrenceCampaignResponse(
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
            campaign.Schedule,
            recurrence = RecurrenceSnapshot(campaign),
            rowVersion = Convert.ToBase64String(campaign.RowVersion)
        };
    }
}
