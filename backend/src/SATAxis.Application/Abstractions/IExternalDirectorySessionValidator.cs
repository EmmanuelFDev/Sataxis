namespace SATAxis.Application.Abstractions;

public interface IExternalDirectorySessionValidator
{
    Task<bool> IsValidAsync(string? revision, CancellationToken cancellationToken = default);
}
