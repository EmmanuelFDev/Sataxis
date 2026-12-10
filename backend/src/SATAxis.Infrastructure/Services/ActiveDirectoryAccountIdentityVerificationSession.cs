using System.DirectoryServices.Protocols;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

// Una sesión pertenece a un único origen congelado y a una sola preparación de
// descubrimiento. Sólo reutiliza el transporte: cada identidad se consulta de nuevo.
internal sealed class ActiveDirectoryAccountIdentityVerificationSession : IDisposable
{
    private readonly Dictionary<string, string> _configuration;
    private readonly ActiveDirectoryAccountIdentityReader _reader;
    private readonly CancellationToken _cancellationToken;
    private LdapConnection? _connection;
    private int _inUse;
    private bool _disposed;

    internal ActiveDirectoryAccountIdentityVerificationSession(IReadOnlyDictionary<string, string> configuration,
        ExternalOperationErrorDiagnostics? externalErrors, Guid? connectorId, CancellationToken cancellationToken)
    {
        _configuration = new(configuration, StringComparer.OrdinalIgnoreCase);
        _reader = new(externalErrors, connectorId);
        _cancellationToken = cancellationToken;
    }

    internal async Task<bool> VerifyAsync(EnumeratedAccountIdentity identity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.CompareExchange(ref _inUse, 1, 0) != 0)
            throw new InvalidOperationException("La sesión de verificación AD sólo admite consultas secuenciales.");
        try
        {
            return (await _reader.VerifyWithEvidenceAsync(_configuration, identity, _cancellationToken, this)).Verified;
        }
        catch
        {
            // No repetir la identidad fallida ni conservar una conexión de estado incierto.
            // La siguiente identidad, si la operación continúa, abre otra conexión.
            _connection?.Dispose();
            _connection = null;
            throw;
        }
        finally { Volatile.Write(ref _inUse, 0); }
    }

    internal LdapConnection GetOrOpen(Func<LdapConnection> open) => _connection ??= open();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _connection?.Dispose();
        _connection = null;
        _configuration.Clear();
    }
}
