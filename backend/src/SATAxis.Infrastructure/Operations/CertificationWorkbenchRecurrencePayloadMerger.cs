using System.Text.Json;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRecurrencePayloadMerger
{
    private static readonly string[] RecurrencePropertyNames =
    {
        "recurrenceFrequency",
        "recurrenceWeekDay",
        "recurrenceDayMode",
        "recurrenceDayOfMonth",
        "recurrenceWeekOrdinal",
        "recurrenceMonthInterval",
        "recurrenceMonth",
        "recurrenceStartLocal",
        "recurrenceEndLocalDate",
        "recurrenceMaxOccurrences"
    };

    internal static string MergeRecurrenceIntoStoredPayload(
        JsonElement storedPayload,
        JsonElement recurrencePayload
    )
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            storedPayload.GetRawText()
        ) ?? new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var propertyName in RecurrencePropertyNames)
        {
            if (recurrencePayload.TryGetProperty(
                propertyName,
                out var value
            ))
            {
                values[propertyName] = value.Clone();
            }
        }

        values["executionMode"] = JsonSerializer.SerializeToElement("Recurring");
        values["scheduleType"] = JsonSerializer.SerializeToElement("Recurring");
        return JsonSerializer.Serialize(values);
    }
}
