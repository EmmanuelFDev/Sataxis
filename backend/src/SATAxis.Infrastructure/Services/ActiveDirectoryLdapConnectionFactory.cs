using System.DirectoryServices.Protocols;
using System.Net;

namespace SATAxis.Infrastructure.Services;

internal static class ActiveDirectoryLdapConnectionFactory
{
    internal const string DefaultAuthenticationType = "Negotiate";

    internal static string? ResolveCredentialDomain(
        string? authenticationType,
        string? domainDns,
        string? domainNetbios
    )
    {
        var dns = string.IsNullOrWhiteSpace(domainDns) ? null : domainDns.Trim();
        var netbios = string.IsNullOrWhiteSpace(domainNetbios) ? null : domainNetbios.Trim();

        return ParseAuthenticationType(authenticationType) switch
        {
            AuthType.Negotiate or AuthType.Kerberos => dns ?? netbios,
            AuthType.Ntlm => netbios ?? dns,
            _ => netbios ?? dns
        };
    }

    internal static LdapConnection Open(
        string server,
        int port,
        bool useSsl,
        bool trustAllCertificates,
        int timeoutSeconds,
        string? authenticationType,
        string? username,
        string? password,
        string? domain,
        CancellationToken cancellationToken = default,
        Guid? performanceConnectorId = null
    )
    {
        var authType = ParseAuthenticationType(authenticationType);
        if (authType == AuthType.Basic && !useSsl)
        {
            throw new InvalidOperationException("La autenticación LDAP Basic requiere LDAPS/SSL para proteger la credencial.");
        }
        if (authType == AuthType.Basic && string.IsNullOrWhiteSpace(username))
        {
            throw new InvalidOperationException("La autenticación LDAP Basic requiere un usuario de bind.");
        }
        var usernameIncludesDomain = string.IsNullOrWhiteSpace(username)
            || username.Contains('\\')
            || username.Contains('@');
        if (authType == AuthType.Kerberos && !usernameIncludesDomain && string.IsNullOrWhiteSpace(domain))
        {
            throw new InvalidOperationException("Kerberos requiere un dominio cuando el usuario no lo incluye.");
        }
        if (authType == AuthType.Ntlm && !usernameIncludesDomain && string.IsNullOrWhiteSpace(domain))
        {
            throw new InvalidOperationException("NTLM requiere un dominio cuando el usuario no lo incluye.");
        }

        var identifier = new LdapDirectoryIdentifier(server, port, false, false);
        LdapConnection connection = cancellationToken.CanBeCanceled
            ? new ActiveDirectoryOperationConnection(identifier, cancellationToken)
            : new LdapConnection(identifier);
        connection.AuthType = authType;
        connection.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 3600));
        connection.SessionOptions.ProtocolVersion = 3;
        connection.SessionOptions.SendTimeout = connection.Timeout;
        connection.SessionOptions.SecureSocketLayer = useSsl;
        if (trustAllCertificates)
        {
            connection.SessionOptions.VerifyServerCertificate = (_, _) => true;
        }

        var deferredCleanup = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            void Bind()
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var bindTiming = performanceConnectorId.HasValue
                    ? SATAxis.Infrastructure.Diagnostics.CertificationPerformanceSession.Measure("descubrimiento.ad.verificacion.apertura.bind", performanceConnectorId) : null;
                if (authType == AuthType.Anonymous || string.IsNullOrWhiteSpace(username)) connection.Bind();
                else connection.Bind(BuildCredential(authType, username, password ?? string.Empty, domain));
                bindTiming?.Complete();
            }
            if (cancellationToken.CanBeCanceled)
            {
                // Bind no admite Abort en la API .NET. Una cancelación abandona sólo la
                // autenticación; la conexión nunca se entrega para consultar o modificar AD.
                var binding = Task.Run(Bind, CancellationToken.None);
                try { binding.WaitAsync(cancellationToken).GetAwaiter().GetResult(); }
                catch (OperationCanceledException)
                {
                    deferredCleanup = true;
                    _ = binding.ContinueWith(completed => { _ = completed.Exception; connection.Dispose(); },
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    throw;
                }
                using var optionsTiming = performanceConnectorId.HasValue
                    ? SATAxis.Infrastructure.Diagnostics.CertificationPerformanceSession.Measure("descubrimiento.ad.verificacion.apertura.opciones", performanceConnectorId) : null;
                connection.AutoBind = false;
                connection.SessionOptions.AutoReconnect = false;
                optionsTiming?.Complete();
            }
            else Bind();
            cancellationToken.ThrowIfCancellationRequested();
            return connection;
        }
        catch (LdapException exception)
        {
            if (!deferredCleanup) connection.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw DescribeConnectionFailure(exception);
        }
        catch
        {
            if (!deferredCleanup) connection.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
    }

    internal static LdapException DescribeConnectionFailure(LdapException exception)
    {
        var message = exception.ErrorCode switch
        {
            49 => "El servidor LDAP rechazó la autenticación. Revise el usuario y la credencial protegida.",
            50 => "La credencial LDAP no tiene permisos suficientes para establecer esta conexión.",
            81 or 91 => "No se pudo conectar con el servidor LDAP. Revise la red, el servidor, el puerto y la configuración TLS.",
            85 => "Se agotó el tiempo de conexión con el servidor LDAP.",
            _ => "No se pudo establecer la conexión LDAP. Revise la configuración del servidor y la autenticación."
        };
        // El diagnóstico del proveedor puede contener datos del bind. Conservar sólo el código estable.
        return new LdapException(exception.ErrorCode, $"{message} Código LDAP: {exception.ErrorCode}.");
    }

    private static AuthType ParseAuthenticationType(
        string? value
    )
    {
        var normalized = (value ?? DefaultAuthenticationType)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Trim();
        return normalized.ToLowerInvariant() switch
        {
            "" or "negotiate" or "windows" or "windowsintegrated" => AuthType.Negotiate,
            "kerberos" => AuthType.Kerberos,
            "ntlm" => AuthType.Ntlm,
            "basic" or "simple" or "simplebind" => AuthType.Basic,
            "anonymous" or "none" => AuthType.Anonymous,
            _ => throw new InvalidOperationException(
                $"El método de autenticación LDAP '{value}' no es válido. Valores permitidos: Negotiate, Kerberos, Ntlm, Basic o Anonymous.")
        };
    }

    internal static NetworkCredential BuildCredential(
        AuthType authenticationType,
        string username,
        string password,
        string? defaultDomain
    )
    {
        var user = username.Trim();
        if (user.Contains('\\'))
        {
            var parts = user.Split('\\', 2);
            return new NetworkCredential(parts[1], password, parts[0]);
        }
        if (user.Contains('@'))
        {
            return new NetworkCredential(user, password);
        }
        if (user.Contains('='))
        {
            return new NetworkCredential(user, password);
        }
        if (authenticationType is AuthType.Negotiate or AuthType.Kerberos
            && !string.IsNullOrWhiteSpace(defaultDomain)
            && defaultDomain.Contains('.'))
        {
            // Usar el UPN implícito de Active Directory para un usuario sin calificar
            // y un dominio DNS. Los UPN, DN y usuarios con dominio explícitos
            // conservan su identidad y no se reinterpretan.
            return new NetworkCredential($"{user}@{defaultDomain.Trim()}", password);
        }
        return string.IsNullOrWhiteSpace(defaultDomain)
            ? new NetworkCredential(user, password)
            : new NetworkCredential(user, password, defaultDomain);
    }
}
