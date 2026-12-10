namespace SATAxis.Application.Abstractions;

public interface IDirectoryAuthorizationSessionRetention
{
    Task RemoveExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
