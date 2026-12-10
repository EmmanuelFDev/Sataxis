using System.ComponentModel.DataAnnotations;
using System.DirectoryServices.Protocols;

namespace SATAxis.Infrastructure.Services;

public sealed class ExternalDirectoryConnectionProbe : IExternalDirectoryConnectionProbe
{
    private readonly ExternalOperationErrorDiagnostics? _diagnostics;
    public ExternalDirectoryConnectionProbe(ExternalOperationErrorDiagnostics? diagnostics = null) => _diagnostics = diagnostics;

    public async Task VerifyAsync(ActiveDirectoryOptions options, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try
        {
            await Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(options.SearchBaseDn))
                    throw new ValidationException("Configure la Base DN para buscar los Usuarios del Sistema.");
                using var connection = Open(options, budget.Token);
                var response = (SearchResponse)connection.SendRequest(new SearchRequest(options.SearchBaseDn,
                    "(objectClass=*)", SearchScope.Base, "distinguishedName"));
                if (response.Entries.Count != 1) throw new ValidationException("No se pudo leer la Base DN configurada.");
                budget.Token.ThrowIfCancellationRequested();
            }, budget.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException exception)
        {
            var failure = new ValidationException($"La comprobación de AD superó el tiempo máximo de {options.TimeoutSeconds} segundos.",
                new TimeoutException("Se agotó el tiempo de la conexión técnica AD.", exception));
            if (_diagnostics is not null)
                await _diagnostics.CaptureAsync(failure, new("LDAP", "Probar Directorio externo", options.Server), [options.BindPassword]);
            throw failure;
        }
        catch (ValidationException) { throw; }
        catch (Exception exception)
        {
            var failure = new ValidationException("No se pudo verificar la conexión técnica y la lectura de la Base DN. Revise conectividad, credenciales y permisos de lectura.", exception);
            if (_diagnostics is not null)
                await _diagnostics.CaptureAsync(failure, new("LDAP", "Probar Directorio externo", options.Server), [options.BindPassword]);
            throw failure;
        }
    }

    internal static LdapConnection Open(ActiveDirectoryOptions options, CancellationToken token,
        string? username = null, string? password = null)
    {
        var connection = ActiveDirectoryLdapConnectionFactory.Open(options.Server, options.Port, options.UseSsl,
            options.TrustAllCertificates, options.TimeoutSeconds, options.AuthenticationType,
            username ?? options.BindUser, password ?? options.BindPassword, options.Domain, token);
        try
        {
            connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }
}
