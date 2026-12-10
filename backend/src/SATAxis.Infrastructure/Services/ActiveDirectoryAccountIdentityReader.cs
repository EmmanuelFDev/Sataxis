using System.DirectoryServices.Protocols;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

/// <summary>Lectura paginada de usuarios AD, sin membresías ni filtros de la política.</summary>
public sealed partial class ActiveDirectoryAccountIdentityReader
{
    private async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateCoreAsync(
        IReadOnlyDictionary<string, string> configuration, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("La enumeración de Cuentas AD requiere Windows.");
        string? First(params string[] keys) => keys.Select(k => configuration.GetValueOrDefault(k))
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        int Number(int fallback, params string[] keys) => int.TryParse(First(keys), out var result) ? result : fallback;
        bool Flag(params string[] keys) => bool.TryParse(First(keys), out var result) && result;
        var server = First("server", "ldapServer", "host") ?? throw new InvalidOperationException("Falta el servidor LDAP.");
        var baseDn = First("baseDn", "searchBaseDn") ?? throw new InvalidOperationException("Falta la Base DN del origen que se debe enumerar.");
        var useSsl = Flag("useSsl", "ssl", "ldaps");
        var timeout = Math.Clamp(Number(30, "timeoutSeconds", "timeout"), 5, 120);
        var attribute = First("accountAttribute", "userNameAttribute") ?? "sAMAccountName";
        var authentication = First("ldapAuthentication", "authenticationType", "authType");
        var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(authentication,
            First("domainDns"), First("domainNetbios", "domain", "defaultDomain"));
        var request = CreateRequest(baseDn, attribute, Math.Clamp(Number(1000, "accountEnumerationPageSize"), 100, 1000));
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = ActiveDirectoryLdapConnectionFactory.Open(server, Number(useSsl ? 636 : 389, "port", "ldapPort"),
            useSsl, Flag("trustAllCertificates"), timeout,
            authentication,
            First("bindUser", "username", "serviceAccount") ?? "", First("bindPassword", "password") ?? "",
            domain, cancellationToken);
        connection.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
        var pageRequest = request.Controls.OfType<PageResultRequestControl>().Single();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = (SearchResponse)connection.SendRequest(request);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.ResultCode != ResultCode.Success || response.References.Count != 0)
                throw new InvalidOperationException("La enumeración LDAP no cubrió todo el origen; se recibió una respuesta parcial o una referencia a otro destino.");
            foreach (SearchResultEntry entry in response.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var names = entry.Attributes[attribute];
                var sids = entry.Attributes["objectSid"];
                if (names is null || names.Count != 1 || names[0] is not string name || string.IsNullOrWhiteSpace(name)
                    || name.Length > AccountNamePolicyTemplate.MaximumValueLength
                    || sids is null || sids.Count != 1 || sids.GetValues(typeof(byte[]))[0] is not byte[] sidBytes)
                    throw new InvalidOperationException("LDAP devolvió una Cuenta sin nombre o SID válido; la cobertura quedó incompleta.");
                var sid = new SecurityIdentifier(sidBytes, 0).Value;
                if (!ids.Add(sid))
                    throw new InvalidOperationException("LDAP devolvió un SID repetido durante la paginación; la cobertura quedó incompleta.");
                var guids = entry.Attributes["objectGUID"];
                var objectGuid = guids is { Count: 1 } && guids.GetValues(typeof(byte[]))[0] is byte[] { Length: 16 } bytes
                    ? new Guid(bytes).ToString("D") : string.Empty;
                yield return new EnumeratedAccountIdentity(sid, name)
                {
                    ContinuityEvidenceJson = JsonSerializer.Serialize(new { objectGuid })
                };
            }
            var cookie = RequirePageCookie(response.Controls);
            if (cookie.Length == 0) yield break;
            pageRequest.Cookie = cookie;
        }
    }

    internal static SearchRequest CreateRequest(string baseDn, string accountAttribute, int pageSize)
    {
        if (string.IsNullOrWhiteSpace(baseDn) || string.IsNullOrWhiteSpace(accountAttribute)
            || !char.IsAsciiLetter(accountAttribute[0]) || accountAttribute.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new InvalidOperationException("La Base DN o el atributo de nombre de Cuenta no es válido.");
        if (pageSize is < 100 or > 1000) throw new InvalidOperationException("El tamaño de página LDAP debe estar entre 100 y 1000.");
        var request = new SearchRequest(baseDn, "(&(objectCategory=person)(objectClass=user))", SearchScope.Subtree,
            "objectSid", "objectGUID", accountAttribute);
        request.Controls.Add(new PageResultRequestControl(pageSize) { IsCritical = true });
        return request;
    }

    internal static byte[] RequirePageCookie(DirectoryControl[] controls)
    {
        var pages = controls.OfType<PageResultResponseControl>().ToArray();
        if (pages.Length != 1)
            throw new InvalidOperationException("LDAP no confirmó la paginación; no se puede acreditar que se leyeron todas las Cuentas.");
        return pages[0].Cookie;
    }
}
