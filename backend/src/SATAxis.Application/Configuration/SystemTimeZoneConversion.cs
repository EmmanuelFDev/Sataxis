namespace SATAxis.Application.Configuration;

public static class SystemTimeZoneConversion
{
    public static TimeZoneInfo Resolve(
        string? id
    )
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidTimeZoneException("La zona horaria general de SATAxis no está configurada.");
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidTimeZoneException($"La zona horaria general '{id}' no existe en este servidor.", exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidTimeZoneException($"La zona horaria general '{id}' contiene una configuración inválida.", exception);
        }
    }

    public static (DateTime LocalDateTime, DateTimeOffset OccursAtUtc) ResolveLocal(
        DateTime local,
        TimeZoneInfo timeZone
    )
    {
        var normalized = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var minute = 0; minute <= 180 && timeZone.IsInvalidTime(normalized); minute++)
        {
            normalized = normalized.AddMinutes(1);
        }
        if (timeZone.IsInvalidTime(normalized))
        {
            throw new InvalidTimeZoneException("No se pudo resolver una hora local válida con la zona horaria general.");
        }

        var offset = timeZone.IsAmbiguousTime(normalized)
            ? timeZone.GetAmbiguousTimeOffsets(normalized).Max()
            : timeZone.GetUtcOffset(normalized);
        return (normalized, new DateTimeOffset(normalized, offset).ToUniversalTime());
    }

    public static DateTimeOffset ToUtc(
        DateTimeOffset value
    )
    {
        return value.ToUniversalTime();
    }

    public static DateTimeOffset ToSystemTime(
        DateTimeOffset value,
        TimeZoneInfo timeZone
    )
    {
        return TimeZoneInfo.ConvertTime(value.ToUniversalTime(), timeZone);
    }

    public static string ToIanaId(
        TimeZoneInfo timeZone
    )
    {
        if (timeZone.Id.Contains('/'))
        {
            return timeZone.Id;
        }
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(timeZone.Id, out var ianaId))
        {
            return ianaId;
        }
        throw new InvalidTimeZoneException($"La zona horaria general '{timeZone.Id}' no tiene una equivalencia IANA disponible para el frontend.");
    }

    public static string OffsetText(
        TimeSpan offset
    )
    {
        return $"{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration():hh\\:mm}";
    }
}
