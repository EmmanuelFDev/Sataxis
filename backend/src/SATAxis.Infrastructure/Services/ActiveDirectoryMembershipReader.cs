using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Security.Principal;

namespace SATAxis.Infrastructure.Services;

/// <summary>Separa el vínculo administrable de los otros orígenes del grupo consultado.</summary>
internal static class ActiveDirectoryMembershipReader
{
    internal static (bool Direct, bool Primary, bool? Nested, string PrimarySid, string Coverage) Read(
        LdapConnection connection, string userDn, string groupDn, string groupSid)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("La lectura de identidad de grupos AD requiere Windows.");
        var user = (SearchResponse)connection.SendRequest(new SearchRequest(userDn, "(objectClass=user)",
            SearchScope.Base, "objectSid", "primaryGroupID"));
        if (user.Entries.Count != 1 || user.Entries[0].Attributes["objectSid"]?[0] is not byte[] sidBytes
            || user.Entries[0].Attributes["primaryGroupID"]?[0] is not string primaryId)
            throw new InvalidOperationException("No se pudo comprobar la identidad y el grupo primario de la Cuenta AD.");
        var primarySid = PrimaryGroupSid(new SecurityIdentifier(sidBytes, 0).Value, primaryId);
        var primary = string.Equals(primarySid, groupSid, StringComparison.OrdinalIgnoreCase);
        bool Matches(string filter) => ((SearchResponse)connection.SendRequest(new SearchRequest(
            groupDn, $"(&(objectClass=group){filter})", SearchScope.Base, "distinguishedName"))).Entries.Count == 1;
        var direct = Matches($"(member={Escape(userDn)})");
        if (direct)
            return (true, primary, null, primarySid,
                "Vínculo directo comprobado. Las rutas anidadas coexistentes no fueron evaluadas.");
        try
        {
            var nested = Matches($"(member:1.2.840.113556.1.4.1941:={Escape(userDn)})");
            return (false, primary, nested, primarySid,
                "Lectura transitiva de vínculos member en el servidor consultado; no acredita acceso efectivo a recursos ni rutas derivadas del grupo primario.");
        }
        catch (DirectoryOperationException)
        {
            return (false, primary, null, primarySid,
                "No se pudo comprobar la pertenencia anidada; se conserva la evidencia directa y del grupo primario.");
        }
    }

    internal static string PrimaryGroupSid(string accountSid, string primaryGroupId)
    {
        if (!uint.TryParse(primaryGroupId, NumberStyles.None, CultureInfo.InvariantCulture, out var rid) || rid == 0)
            throw new InvalidOperationException("El identificador del grupo primario AD no es válido.");
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("La lectura del SID del grupo primario AD requiere Windows.");
        var account = new SecurityIdentifier(accountSid);
        var domain = account.AccountDomainSid
            ?? throw new InvalidOperationException("La Cuenta AD no tiene un SID de dominio válido.");
        return $"{domain.Value}-{rid.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string Escape(string value) => value.Replace("\\", "\\5c", StringComparison.Ordinal)
        .Replace("*", "\\2a", StringComparison.Ordinal).Replace("(", "\\28", StringComparison.Ordinal)
        .Replace(")", "\\29", StringComparison.Ordinal).Replace("\0", "\\00", StringComparison.Ordinal);
}
