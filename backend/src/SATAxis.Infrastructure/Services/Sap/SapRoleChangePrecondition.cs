using System.Security.Cryptography;
using System.Text;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>
/// Fotografía inmutable de roles ligada al origen canónico y al nombre consultado.
/// No acredita continuidad después de borrar/recrear la Cuenta, ni bloquea escrituras concurrentes.
/// Comparar exige una lectura fresca: el contexto RFC puede conservar datos anteriores en SAP.
/// </summary>
public sealed record SapRoleChangePrecondition
{
    public string SourceScope { get; }
    public string AccountName { get; }
    public string AssignmentFingerprint { get; }

    private SapRoleChangePrecondition(string sourceScope, string accountName, string fingerprint)
    {
        SourceScope = sourceScope; AccountName = accountName;
        AssignmentFingerprint = fingerprint;
    }

    internal static bool IsValidScope(string scope) => !string.IsNullOrWhiteSpace(scope) && scope.Length <= 256
        && scope == scope.Trim() && !scope.Any(char.IsControl);

    internal static bool IsCompleteRead(SapBridgeResponse read, string accountName) => read.Success
        && read.ConnectionVerified && read.NcoLoaded && read.Operation == SapBridgeProtocol.ReadUserRoles
        && read.AccountName == accountName && !string.IsNullOrWhiteSpace(accountName) && accountName.Length <= 12
        && accountName == accountName.Trim() && !accountName.Any(char.IsControl) && string.IsNullOrEmpty(read.ErrorCode)
        && read.Returns is not null && read.Returns.All(value => value is not null && value.Type is "S" or "I" or "")
        && read.Accounts is not null && read.Accounts.Length == 0 && SapRoleAssignmentValidation.IsValidSet(read.Roles);

    internal static SapRoleChangePrecondition? Capture(string sourceScope, SapBridgeResponse read)
    {
        if (!IsValidScope(sourceScope) || !IsCompleteRead(read, read.AccountName)) return null;

        // Formato versionado: strings UTF-8 con longitud prefijada, orden ordinal, sin normalizar ORG_FLAG ni vigencias.
        // El hash cubre TODAS las asignaciones, incluidas las ajenas al rol que se quiere cambiar.
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, new UTF8Encoding(false, true), leaveOpen: true))
        {
            foreach (var value in new[] { "SapRoleSnapshotV2", sourceScope, read.AccountName }) writer.Write(value);
            writer.Write(read.Roles.Length);
            foreach (var role in read.Roles.OrderBy(value => value.RoleName, StringComparer.Ordinal)
                .ThenBy(value => value.ValidFrom, StringComparer.Ordinal).ThenBy(value => value.ValidTo, StringComparer.Ordinal)
                .ThenBy(value => value.OriginFlag, StringComparer.Ordinal))
            {
                writer.Write(role.RoleName); writer.Write(role.ValidFrom); writer.Write(role.ValidTo); writer.Write(role.OriginFlag);
            }
        }
        return new(sourceScope, read.AccountName, Convert.ToHexString(SHA256.HashData(bytes.ToArray())));
    }

    internal string Compare(string sourceScope, SapBridgeResponse current)
    {
        if (sourceScope != SourceScope) return "AccountSourceChanged";
        var observed = Capture(sourceScope, current);
        if (observed is null) return "IncompleteRead";
        if (observed.AccountName != AccountName) return "AccountNameChanged";
        return observed.AssignmentFingerprint == AssignmentFingerprint ? "" : "ConcurrentRoleChange";
    }
}
