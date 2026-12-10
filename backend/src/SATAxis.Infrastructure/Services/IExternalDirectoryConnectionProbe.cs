namespace SATAxis.Infrastructure.Services;

public interface IExternalDirectoryConnectionProbe
{
    Task VerifyAsync(ActiveDirectoryOptions options, CancellationToken cancellationToken);
}
