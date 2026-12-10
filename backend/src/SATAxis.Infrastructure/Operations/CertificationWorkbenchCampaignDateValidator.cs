using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchCampaignDateValidator
{
    internal static string? Validate(
        JsonElement payload,
        TimeZoneInfo systemTimeZone
    )
    {
        var executionMode = CertificationSchedulingPolicy.NormalizeExecutionMode(
            CertificationWorkbenchPayloadReader.StringProp(
                payload,
                "executionMode"
            )
        );
        if (string.Equals(
            executionMode,
            CertificationSchedulingPolicy.Recurring,
            StringComparison.Ordinal
        ))
        {
            var (definition, recurrenceError) = CertificationWorkbenchRecurrenceDefinitionReader.Read(payload);
            if (recurrenceError is not null)
            {
                return recurrenceError;
            }

            var firstOccurrence = CertificationRecurrenceSchedule.GetOccurrence(
                definition!,
                1,
                systemTimeZone
            );
            return firstOccurrence is null
                || !CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
                    firstOccurrence.OccursAtUtc,
                    DateTimeOffset.UtcNow
                )
                    ? "La fecha y hora de inicio de la recurrencia debe corresponder al minuto actual o ser futura."
                    : null;
        }

        if (!CertificationSchedulingPolicy.IsSupportedExecutionMode(executionMode))
        {
            return "La modalidad debe ser Ejecutar ahora, Programar una vez o Recurrente.";
        }

        if (!string.Equals(
            executionMode,
            CertificationSchedulingPolicy.ScheduleOnce,
            StringComparison.Ordinal
        ))
        {
            return null;
        }

        var startAt = CertificationWorkbenchPayloadReader.DateProp(
            payload,
            "startAt",
            systemTimeZone
        );
        if (!startAt.HasValue
            || !CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
                startAt.Value,
                DateTimeOffset.UtcNow
            ))
        {
            return "La fecha programada debe corresponder al minuto actual o ser futura.";
        }

        return null;
    }
}
