using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed class SystemTimeZoneProvider : ISystemTimeZoneProvider
{
    private readonly IApplicationDataSession _data;

    public SystemTimeZoneProvider(
        IApplicationDataSession data
    )
    {
        _data = data;
    }

    public async Task<TimeZoneInfo> GetAsync(
        CancellationToken cancellationToken = default
    )
    {
        var id = await _data.QueryAll<SystemParameter>()
            .Where(parameter => !parameter.IsDeleted && parameter.Key == SystemTimeZoneParameter.Key)
            .OrderByDescending(parameter => parameter.UpdatedAt ?? parameter.CreatedAt)
            .Select(parameter => parameter.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return SystemTimeZoneConversion.Resolve(id);
    }

    public async Task<SystemTimeZoneDescriptor> GetDescriptorAsync(
        CancellationToken cancellationToken = default
    )
    {
        var timeZone = await GetAsync(cancellationToken);
        var utcNow = DateTimeOffset.UtcNow;
        var localNow = SystemTimeZoneConversion.ToSystemTime(utcNow, timeZone);
        return new SystemTimeZoneDescriptor(
            timeZone.Id,
            timeZone.DisplayName,
            SystemTimeZoneConversion.ToIanaId(timeZone),
            SystemTimeZoneConversion.OffsetText(localNow.Offset),
            utcNow,
            DateTime.SpecifyKind(localNow.DateTime, DateTimeKind.Unspecified));
    }
}
