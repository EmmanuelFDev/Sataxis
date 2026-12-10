using SATAxis.Application.Auth;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ActiveDirectoryAuthenticator
{
    public async Task<ExternalDirectoryLoginResult> ReadAuthorizationAsync(string login, string expectedObjectId,
        string expectedSecurityIdentifier, CancellationToken cancellationToken = default)
    {
        var options = new ActiveDirectoryOptions();
        try
        {
            await using var lease = await ExternalDirectoryChangeLock.AcquireAsync(_db, false, cancellationToken);
            options = await LoadOptionsAsync(cancellationToken);
            if (!options.Enabled || string.IsNullOrWhiteSpace(expectedObjectId) || string.IsNullOrWhiteSpace(expectedSecurityIdentifier))
                return Failed(login, "No se puede verificar la identidad AD de la sesión.");
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            return await Task.Run(() =>
            {
                using var connection = ExternalDirectoryConnectionProbe.Open(options, budget.Token);
                var entry = FindUser(connection, options, login);
                if (entry is null || IsDisabled(entry)) return Failed(login, "El usuario AD no existe o está deshabilitado.");
                var result = ToResult(connection, options, entry, budget.Token);
                // Un SID nuevo se asocia al volver a autenticar, nunca desde una sesión anterior.
                return !string.Equals(expectedObjectId, result.ObjectId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(expectedSecurityIdentifier, result.SecurityIdentifier, StringComparison.OrdinalIgnoreCase)
                    ? Failed(login, "La identidad AD cambió. Vuelva a iniciar sesión.") : result;
            }, budget.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return Failed(login, "La comprobación de Active Directory superó el tiempo máximo permitido."); }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            await CaptureFailureAsync(exception, "Consultar autorización externa", options);
            return Failed(login, "No se pudieron comprobar la identidad y los grupos AD de la sesión.");
        }
    }
}
