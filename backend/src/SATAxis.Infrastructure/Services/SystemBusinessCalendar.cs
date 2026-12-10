using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class SystemBusinessCalendar
{
    internal static async Task<DateOnly> DateAtAsync(
        SataxisDbContext db,
        DateTimeOffset instant,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await DateAtAsync(new EfApplicationDataSession(db), instant, cancellationToken);
        }
        catch (InvalidTimeZoneException) when (!db.Database.IsRelational())
        {
            // InMemory sólo cubre lógica sin semántica de zona. Los proveedores
            // relacionales mantienen el cierre seguro si falta la configuración.
            return BusinessCalendarDate.FromInstant(instant, TimeZoneInfo.Utc);
        }
    }

    internal static async Task<TimeZoneInfo> GetTimeZoneAsync(
        SataxisDbContext db,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetTimeZoneAsync(new EfApplicationDataSession(db), cancellationToken);
        }
        catch (InvalidTimeZoneException) when (!db.Database.IsRelational())
        {
            return TimeZoneInfo.Utc;
        }
    }

    internal static Task<TimeZoneInfo> GetTimeZoneAsync(
        IApplicationDataSession data,
        CancellationToken cancellationToken = default) =>
        new SystemTimeZoneProvider(data).GetAsync(cancellationToken);

    internal static async Task<DateOnly> DateAtAsync(
        IApplicationDataSession data,
        DateTimeOffset instant,
        CancellationToken cancellationToken = default)
    {
        var timeZone = await GetTimeZoneAsync(data, cancellationToken);
        return BusinessCalendarDate.FromInstant(instant, timeZone);
    }
}
