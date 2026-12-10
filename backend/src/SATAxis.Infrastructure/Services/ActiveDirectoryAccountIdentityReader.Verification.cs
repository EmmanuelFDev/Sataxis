using System.DirectoryServices.Protocols;
using System.Security.Principal;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Diagnostics;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ActiveDirectoryAccountIdentityReader
{
    private async Task<AccountIdentityVerification> VerifyCoreAsync(IReadOnlyDictionary<string, string> configuration,
        EnumeratedAccountIdentity identity, CancellationToken cancellationToken,
        ActiveDirectoryAccountIdentityVerificationSession? session = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("La lectura LDAP requiere Windows.");
        string? First(params string[] keys) => keys.Select(k => configuration.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        int Number(int fallback, params string[] keys) => int.TryParse(First(keys), out var result) ? result : fallback;
        bool Flag(params string[] keys) => bool.TryParse(First(keys), out var result) && result;
        var ssl = Flag("useSsl", "ssl", "ldaps");
        var timeout = Math.Clamp(Number(30, "timeoutSeconds", "timeout"), 5, 120);
        var attribute = First("accountAttribute", "userNameAttribute") ?? "sAMAccountName";
        var authentication = First("ldapAuthentication", "authenticationType", "authType");
        var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(authentication,
            First("domainDns"), First("domainNetbios", "domain", "defaultDomain"));
        var baseDn = First("baseDn", "searchBaseDn") ?? throw new AccountNamePolicyException("Falta la Base DN del origen LDAP.");
        var request = CreateRequest(baseDn, attribute, 100);
        request.Controls.Clear(); request.SizeLimit = 2;
        var sid = new SecurityIdentifier(identity.ExternalId);
        var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0);
        request.Filter = "(&(objectCategory=person)(objectClass=user)(objectSid=" + string.Concat(bytes.Select(b => "\\" + b.ToString("X2"))) + "))";
        await Task.Yield(); cancellationToken.ThrowIfCancellationRequested();
        LdapConnection OpenConnection()
        {
            using var openingTiming = CertificationPerformanceSession.Measure("descubrimiento.ad.verificacion.apertura", _connectorId);
            var opened = ActiveDirectoryLdapConnectionFactory.Open(First("server", "ldapServer", "host") ?? "", Number(ssl ? 636 : 389, "port", "ldapPort"),
                ssl, Flag("trustAllCertificates"), timeout, authentication,
                First("bindUser", "username", "serviceAccount") ?? "", First("bindPassword", "password") ?? "", domain, cancellationToken, _connectorId);
            try
            {
                opened.SessionOptions.ReferralChasing = ReferralChasingOptions.None;
                openingTiming?.Complete();
                return opened;
            }
            catch { opened.Dispose(); throw; }
        }
        using var ownedConnection = session is null ? OpenConnection() : null;
        var connection = ownedConnection ?? session!.GetOrOpen(OpenConnection);
        SearchResponse response;
        using (var queryTiming = CertificationPerformanceSession.Measure("descubrimiento.ad.verificacion.consulta", _connectorId))
        {
            response = (SearchResponse)connection.SendRequest(request);
            queryTiming?.Complete(response.Entries.Count);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (response.ResultCode != ResultCode.Success || response.References.Count != 0 || response.Entries.Count != 1) return new(false);
        var entry = response.Entries[0];
        var guids = entry.Attributes["objectGUID"];
        var objectGuid = guids is { Count: 1 } && guids.GetValues(typeof(byte[]))[0] is byte[] { Length: 16 } guidBytes
            ? new Guid(guidBytes).ToString("D") : string.Empty;
        if (identity.ContinuityEvidenceJson != "{}"
            && identity.ContinuityEvidenceJson != JsonSerializer.Serialize(new { objectGuid })) return new(false);
        var verified = !string.IsNullOrWhiteSpace(entry.DistinguishedName)
            && entry.Attributes[attribute]?.Count == 1 && entry.Attributes[attribute][0] is string name && name == identity.Name
            && entry.Attributes["objectSid"]?.Count == 1 && entry.Attributes["objectSid"].GetValues(typeof(byte[]))[0] is byte[] actual
            && new SecurityIdentifier(actual, 0).Value == identity.ExternalId;
        return new(verified, verified ? entry.DistinguishedName : null);
    }
}
