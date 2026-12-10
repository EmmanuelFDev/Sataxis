using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

/// <summary>Sentencias del mecanismo de tabla; identificadores delimitados y valores parametrizados.</summary>
internal sealed record SqlEntitlementTableCommands(string Query, string Grant, string Revoke)
{
    // La lectura previa de una escritura no debe conservar un rango compartido
    // que luego deba convertirse en rango de actualización o inserción.
    internal string MutationQuery { get; init; } = Query;

    internal static SqlEntitlementTableCommands Build(ConnectorAccessMechanismConfiguration mechanism)
    {
        static string Quote(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Contains('\0'))
                throw new InvalidOperationException("El identificador SQL debe contener entre 1 y 128 caracteres válidos.");
            return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
        }
        var table = $"{Quote(mechanism.Schema)}.{Quote(mechanism.Table)}";
        var account = Quote(mechanism.AccountColumn);
        var access = Quote(mechanism.AccessColumn);
        var key = mechanism.AccountKey == "ExternalId" ? "@ExternalAccountId" : "@ResolvedAccountName";
        var columns = $"{account}, {access}";
        var values = $"{key}, @ResourceExternalReference";
        var accountPredicate = $"{account} = {key}";
        if (!string.IsNullOrWhiteSpace(mechanism.ApplicationColumn))
        {
            var application = Quote(mechanism.ApplicationColumn);
            columns += $", {application}";
            values += ", @ExternalApplicationIdentifier";
            accountPredicate += $" AND {application} = @ExternalApplicationIdentifier";
        }
        var predicate = $"{accountPredicate} AND {access} = @ResourceExternalReference";
        var presence = predicate;
        var grant = $"IF NOT EXISTS (SELECT 1 FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE {predicate}) INSERT INTO {table} ({columns}) VALUES ({values});";
        var revoke = $"DELETE FROM {table} WHERE {predicate};";
        if (!string.IsNullOrWhiteSpace(mechanism.MinimumAccessReference))
        {
            if (!string.IsNullOrWhiteSpace(mechanism.StatusColumn))
                throw new InvalidOperationException("El perfil mínimo no admite una columna de estado.");
            grant = $"UPDATE {table} SET {access} = @ResourceExternalReference WHERE {accountPredicate};";
            revoke = $"UPDATE {table} SET {access} = @MechanismMinimumAccessReference WHERE {predicate};";
        }
        if (!string.IsNullOrWhiteSpace(mechanism.StatusColumn))
        {
            var status = Quote(mechanism.StatusColumn);
            presence += $" AND {status} = @MechanismActiveValue";
            grant = $"IF EXISTS (SELECT 1 FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE {predicate}) UPDATE {table} SET {status} = @MechanismActiveValue WHERE {predicate}; ELSE INSERT INTO {table} ({columns}, {status}) VALUES ({values}, @MechanismActiveValue);";
            revoke = $"UPDATE {table} SET {status} = @MechanismRevokedValue WHERE {predicate};";
        }
        return new($"SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM {table} WHERE {presence}) THEN 1 ELSE 0 END AS bit);", grant, revoke)
        {
            MutationQuery = $"SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM {table} WITH (UPDLOCK, HOLDLOCK) WHERE {presence}) THEN 1 ELSE 0 END AS bit);"
        };
    }
}
