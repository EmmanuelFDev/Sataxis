using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRecurrenceDefinitionReader
{
    internal static (
        CertificationRecurrenceDefinition? Definition,
        string? Error
    ) Read(
        JsonElement payload
    )
    {
        var frequency = (CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceFrequency"
        ) ?? string.Empty).Trim();
        frequency = CertificationRecurrenceFrequencies.All
            .FirstOrDefault(value => string.Equals(
                value,
                frequency,
                StringComparison.OrdinalIgnoreCase
            ))
            ?? frequency;
        var weekDayText = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceWeekDay"
        )?.Trim();
        DayOfWeek? weekDay = null;
        if (!string.IsNullOrWhiteSpace(weekDayText))
        {
            if (!Enum.TryParse<DayOfWeek>(
                weekDayText,
                true,
                out var parsedWeekDay
            ))
            {
                return (
                    null,
                    "Seleccioná un día de la semana válido para la recurrencia."
                );
            }

            weekDay = parsedWeekDay;
        }

        var dayModeText = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceDayMode"
        )?.Trim();
        var dayMode = CertificationRecurrenceDayModes.All
            .FirstOrDefault(value => string.Equals(
                value,
                dayModeText,
                StringComparison.OrdinalIgnoreCase
            ));
        var weekOrdinalText = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceWeekOrdinal"
        )?.Trim();
        var weekOrdinal = CertificationRecurrenceWeekOrdinals.All
            .FirstOrDefault(value => string.Equals(
                value,
                weekOrdinalText,
                StringComparison.OrdinalIgnoreCase
            ));
        var startText = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceStartLocal"
        );
        if (!DateTime.TryParse(
            startText,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces,
            out var startLocal
        ))
        {
            return (
                null,
                "Ingresá una fecha y hora local inicial válida para la recurrencia."
            );
        }

        startLocal = DateTime.SpecifyKind(
            startLocal,
            DateTimeKind.Unspecified
        );

        DateTime? endLocalDate = null;
        var endText = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "recurrenceEndLocalDate"
        )?.Trim();
        if (!string.IsNullOrWhiteSpace(endText))
        {
            if (!DateTime.TryParseExact(
                endText,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsedEnd
            ))
            {
                return (
                    null,
                    "Ingresá una fecha final válida para la recurrencia."
                );
            }

            endLocalDate = DateTime.SpecifyKind(
                parsedEnd.Date,
                DateTimeKind.Unspecified
            );
        }

        var definition = new CertificationRecurrenceDefinition(
            frequency,
            startLocal,
            weekDay,
            dayMode,
            CertificationWorkbenchPayloadReader.IntProp(
                payload,
                "recurrenceDayOfMonth"
            ),
            weekOrdinal,
            CertificationWorkbenchPayloadReader.IntProp(
                payload,
                "recurrenceMonthInterval"
            ) ?? 1,
            CertificationWorkbenchPayloadReader.IntProp(
                payload,
                "recurrenceMonth"
            ),
            endLocalDate,
            CertificationWorkbenchPayloadReader.IntProp(
                payload,
                "recurrenceMaxOccurrences"
            )
        );
        return (
            definition,
            CertificationRecurrenceSchedule.Validate(definition)
        );
    }
}
