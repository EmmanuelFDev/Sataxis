namespace SATAxis.Application.Configuration;

public interface ISystemTimeZoneProvider
{
    Task<TimeZoneInfo> GetAsync(
        CancellationToken cancellationToken = default
    );
    Task<SystemTimeZoneDescriptor> GetDescriptorAsync(
        CancellationToken cancellationToken = default
    );
}
