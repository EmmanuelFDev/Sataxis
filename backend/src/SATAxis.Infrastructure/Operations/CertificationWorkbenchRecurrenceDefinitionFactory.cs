using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRecurrenceDefinitionFactory
{
    internal static CertificationRecurrenceDefinition FromCampaign(
        CertificationCampaign campaign
    )
    {
        return new CertificationRecurrenceDefinition(
            campaign.RecurrenceFrequency,
            campaign.RecurrenceStartLocal
                ?? throw new InvalidOperationException("La campaña recurrente no tiene una fecha local inicial."),
            Enum.TryParse<DayOfWeek>(
                campaign.RecurrenceWeekDay,
                out var weekDay
            )
                ? weekDay
                : null,
            string.IsNullOrWhiteSpace(campaign.RecurrenceDayMode)
                ? null
                : campaign.RecurrenceDayMode,
            campaign.RecurrenceDayOfMonth,
            string.IsNullOrWhiteSpace(campaign.RecurrenceWeekOrdinal)
                ? null
                : campaign.RecurrenceWeekOrdinal,
            campaign.RecurrenceMonthInterval,
            campaign.RecurrenceMonth,
            campaign.RecurrenceEndLocalDate,
            campaign.RecurrenceMaxOccurrences
        );
    }
}
