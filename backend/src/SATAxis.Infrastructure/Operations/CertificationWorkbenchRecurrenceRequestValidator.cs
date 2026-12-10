using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchRecurrenceRequestValidator
{
    private readonly ISystemTimeZoneProvider _systemTimeZone;

    internal CertificationWorkbenchRecurrenceRequestValidator(
        ISystemTimeZoneProvider systemTimeZone
    )
    {
        _systemTimeZone = systemTimeZone;
    }

    internal async Task<CertificationWorkbenchRecurrenceRequest> ReadAsync(
        JsonElement payload,
        string pastStartMessage,
        CancellationToken cancellationToken,
        bool allowPastStart = false
    )
    {
        var (definition, definitionError) = CertificationWorkbenchRecurrenceDefinitionReader.Read(payload);
        if (definitionError is not null)
        {
            return new CertificationWorkbenchRecurrenceRequest(
                null,
                null,
                definitionError
            );
        }

        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var firstOccurrence = CertificationRecurrenceSchedule.GetOccurrence(
            definition!,
            1,
            systemTimeZone
        )!;
        if (!allowPastStart && !CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
            firstOccurrence.OccursAtUtc,
            DateTimeOffset.UtcNow
        ))
        {
            return new CertificationWorkbenchRecurrenceRequest(
                null,
                null,
                pastStartMessage
            );
        }

        return new CertificationWorkbenchRecurrenceRequest(
            definition,
            firstOccurrence,
            null
        );
    }
}
