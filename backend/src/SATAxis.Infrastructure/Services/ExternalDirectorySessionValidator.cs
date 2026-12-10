using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class ExternalDirectorySessionValidator(SataxisDbContext db) : IExternalDirectorySessionValidator
{
    public async Task<bool> IsValidAsync(string? revision, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(revision)) return false;
        var state = await ExternalDirectoryConfiguration.ReadStateAsync(db, cancellationToken);
        return state.Enabled && state.ConnectionId.HasValue && string.Equals(state.SessionRevision, revision, StringComparison.Ordinal);
    }
}
