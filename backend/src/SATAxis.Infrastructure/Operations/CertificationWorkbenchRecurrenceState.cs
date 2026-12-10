using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRecurrenceState
{
    internal static bool IsRecurringPayload(
        JsonElement payload
    )
    {
        return string.Equals(
                CertificationWorkbenchPayloadReader.StringProp(
                    payload,
                    "executionMode"
                ),
                "Recurring",
                StringComparison.OrdinalIgnoreCase
            )
            || string.Equals(
                CertificationWorkbenchPayloadReader.StringProp(
                    payload,
                    "scheduleType"
                ),
                "Recurring",
                StringComparison.OrdinalIgnoreCase
            )
            || !string.IsNullOrWhiteSpace(
                CertificationWorkbenchPayloadReader.StringProp(
                    payload,
                    "recurrenceFrequency"
                )
            );
    }

    internal static void ApplyRecurrence(
        CertificationCampaign campaign,
        CertificationRecurrenceDefinition definition,
        CertificationRecurrenceOccurrence firstOccurrence,
        bool shouldIncrementRevision
    )
    {
        campaign.RecurrenceFrequency = definition.Frequency;
        campaign.RecurrenceWeekDay = definition.WeekDay?.ToString() ?? string.Empty;
        campaign.RecurrenceDayMode = definition.DayMode ?? string.Empty;
        campaign.RecurrenceDayOfMonth = definition.DayOfMonth;
        campaign.RecurrenceWeekOrdinal = definition.WeekOrdinal ?? string.Empty;
        campaign.RecurrenceMonthInterval = definition.MonthInterval;
        campaign.RecurrenceMonth = definition.Month;
        campaign.RecurrenceStartLocal = definition.StartLocal;
        campaign.RecurrenceEndLocalDate = definition.EndLocalDate?.Date;
        campaign.RecurrenceMaxOccurrences = definition.MaxOccurrences;
        campaign.RecurrenceRevision = shouldIncrementRevision
            ? campaign.RecurrenceRevision + 1
            : Math.Max(
                1,
                campaign.RecurrenceRevision
            );
        campaign.RecurrenceGeneratedOccurrences = 0;
        campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active;
        campaign.NextOccurrenceAt = firstOccurrence.OccursAtUtc;
        campaign.Schedule = CertificationRecurrenceSchedule.ToCronExpression(definition);
    }

    internal static void ApplyDraftRecurrenceConfiguration(
        CertificationCampaign campaign,
        JsonElement payload
    )
    {
        if (!IsRecurringPayload(payload))
        {
            campaign.RecurrenceFrequency = string.Empty;
            campaign.RecurrenceWeekDay = string.Empty;
            campaign.RecurrenceDayMode = string.Empty;
            campaign.RecurrenceDayOfMonth = null;
            campaign.RecurrenceWeekOrdinal = string.Empty;
            campaign.RecurrenceMonthInterval = 1;
            campaign.RecurrenceMonth = null;
            campaign.RecurrenceStartLocal = null;
            campaign.RecurrenceEndLocalDate = null;
            campaign.RecurrenceMaxOccurrences = null;
            campaign.RecurrenceRevision = 0;
            campaign.RecurrenceGeneratedOccurrences = 0;
            campaign.RecurrenceStatus = string.Empty;
            campaign.NextOccurrenceAt = null;
            return;
        }

        var (definition, error) = CertificationWorkbenchRecurrenceDefinitionReader.Read(payload);
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }

        campaign.RecurrenceFrequency = definition!.Frequency;
        campaign.RecurrenceWeekDay = definition.WeekDay?.ToString() ?? string.Empty;
        campaign.RecurrenceDayMode = definition.DayMode ?? string.Empty;
        campaign.RecurrenceDayOfMonth = definition.DayOfMonth;
        campaign.RecurrenceWeekOrdinal = definition.WeekOrdinal ?? string.Empty;
        campaign.RecurrenceMonthInterval = definition.MonthInterval;
        campaign.RecurrenceMonth = definition.Month;
        campaign.RecurrenceStartLocal = definition.StartLocal;
        campaign.RecurrenceEndLocalDate = definition.EndLocalDate?.Date;
        campaign.RecurrenceMaxOccurrences = definition.MaxOccurrences;
        campaign.RecurrenceRevision = 0;
        campaign.RecurrenceGeneratedOccurrences = 0;
        campaign.RecurrenceStatus = string.Empty;
        campaign.NextOccurrenceAt = null;
        campaign.Schedule = CertificationRecurrenceSchedule.ToCronExpression(definition);
    }

    internal static bool SameRecurrence(
        CertificationCampaign campaign,
        CertificationRecurrenceDefinition definition
    )
    {
        return string.Equals(
                campaign.RecurrenceFrequency,
                definition.Frequency,
                StringComparison.Ordinal
            )
            && string.Equals(
                campaign.RecurrenceWeekDay,
                definition.WeekDay?.ToString() ?? string.Empty,
                StringComparison.Ordinal
            )
            && string.Equals(
                campaign.RecurrenceDayMode,
                definition.DayMode ?? string.Empty,
                StringComparison.Ordinal
            )
            && campaign.RecurrenceDayOfMonth == definition.DayOfMonth
            && string.Equals(
                campaign.RecurrenceWeekOrdinal,
                definition.WeekOrdinal ?? string.Empty,
                StringComparison.Ordinal
            )
            && campaign.RecurrenceMonthInterval == definition.MonthInterval
            && campaign.RecurrenceMonth == definition.Month
            && campaign.RecurrenceStartLocal == definition.StartLocal
            && campaign.RecurrenceEndLocalDate?.Date == definition.EndLocalDate?.Date
            && campaign.RecurrenceMaxOccurrences == definition.MaxOccurrences;
    }
}
