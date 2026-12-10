using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class ExternalDirectoryConfiguration
{
    internal const string ConnectionKey = "ExternalDirectoryTechnicalConnectionId";
    internal const string RevisionKey = "ExternalDirectorySessionRevision";
    internal const string UserFilter = "(&(objectClass=user)(|(sAMAccountName={0})(userPrincipalName={0})(mail={0})))";
    internal const string GroupAttribute = "memberOf";
    internal const string SelectedConnectionMessage = "La Conexión Técnica está seleccionada en Directorio externo. Primero sustituya la conexión o deshabilite AD y quite la selección.";

    internal static async Task<ExternalDirectoryState> ReadStateAsync(SataxisDbContext db, CancellationToken token)
    {
        var keys = new[] { ConnectionKey, RevisionKey, "ActiveDirectoryAuthentication", "ExternalDirectorySearchBaseDn", "ResolveExternalGroups", "ExternalDirectoryAutoProvisionUsers" };
        var rows = await db.SystemParameters.AsNoTracking().Where(x => keys.Contains(x.Key)).ToListAsync(token);
        var values = rows.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt).First().Value, StringComparer.OrdinalIgnoreCase);
        string Value(string key) => values.GetValueOrDefault(key) ?? "";
        return new(Guid.TryParse(Value(ConnectionKey), out var id) ? id : null,
            bool.TryParse(Value("ActiveDirectoryAuthentication"), out var enabled) && enabled,
            Value("ExternalDirectorySearchBaseDn").Trim(),
            !bool.TryParse(Value("ResolveExternalGroups"), out var groups) || groups,
            bool.TryParse(Value("ExternalDirectoryAutoProvisionUsers"), out var provision) && provision,
            string.IsNullOrWhiteSpace(Value(RevisionKey)) ? "initial" : Value(RevisionKey));
    }

    internal static async Task<bool> IsSelectedAsync(SataxisDbContext db, Guid id, CancellationToken token)
        => (await ReadStateAsync(db, token)).ConnectionId == id;

    internal static async Task EnsureConnectionsCanBeRemovedAsync(SataxisDbContext db, IReadOnlyCollection<long> ids, CancellationToken token)
    {
        if (ids.Count == 0) return;
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
        var selected = (await ReadStateAsync(db, token)).ConnectionId;
        if (selected.HasValue && await db.TechnicalConnections.IgnoreQueryFilters()
            .AnyAsync(x => x.PublicId == selected.Value && ids.Contains(x.Id), token))
            throw new InvalidOperationException(SelectedConnectionMessage);
    }

    internal static async Task<ActiveDirectoryOptions> LoadOptionsAsync(
        SataxisDbContext db, IConfigurationSecretProtector secrets, ExternalDirectoryState state, CancellationToken token,
        TechnicalConnection? proposedConnection = null, IReadOnlyDictionary<string, string>? proposedSecrets = null, bool includeSecrets = true)
    {
        var options = new ActiveDirectoryOptions
        {
            Enabled = state.Enabled, SearchBaseDn = state.SearchBaseDn, AutoProvisionUsers = state.AutoProvisionUsers,
            ResolveGroups = state.ResolveGroups, TechnicalConnectionId = state.ConnectionId
        };
        if (state.ConnectionId is null) return options;
        var connection = proposedConnection ?? await db.TechnicalConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.PublicId == state.ConnectionId, token);
        if (connection is null || connection.IsDeleted || connection.Type != TechnicalConnectionTypes.ActiveDirectoryLdap
            || !string.Equals(connection.Status, "Active", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("Seleccione una Conexión Técnica Active Directory activa y disponible.");
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connection.ConfigurationJson ?? "{}")
            ?? new Dictionary<string, JsonElement>();
        var configuration = values.ToDictionary(x => x.Key, x => x.Value.ValueKind == JsonValueKind.String
            ? x.Value.GetString() ?? "" : x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        var parameters = await db.TechnicalConnectionParameters.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connection.Id).ToListAsync(token);
        foreach (var parameter in parameters)
            configuration[parameter.Key] = parameter.IsSensitive && includeSecrets ? secrets.Unprotect(parameter.Value) : parameter.Value;
        if (proposedSecrets is not null)
            foreach (var pair in proposedSecrets) configuration[pair.Key] = pair.Value;
        string First(string fallback, params string[] keys) => keys.Select(key => configuration.GetValueOrDefault(key))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? fallback;
        bool Flag(params string[] keys) => bool.TryParse(First("false", keys), out var value) && value;
        options.ConnectionCode = connection.Code;
        options.ConnectionName = connection.Name;
        options.Server = First("", "ldapServer", "host", "server", "dc");
        options.UseSsl = Flag("useSsl", "ssl", "ldaps");
        options.Port = int.TryParse(First(options.UseSsl ? "636" : "389", "port", "ldapPort"), out var port) ? port : 389;
        options.AuthenticationType = First("Negotiate", "ldapAuthentication", "authenticationType", "authType");
        options.Domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(options.AuthenticationType,
            First("", "domainDns"), First("", "domainNetbios", "domain", "defaultDomain")) ?? "";
        options.TrustAllCertificates = Flag("trustAllCertificates");
        options.BindUser = First("", "username", "bindUser", "user", "credentialUser");
        var password = First("", "password", "bindPassword", "credentialPassword");
        options.BindCredentialConfigured = password.Length > 0 || options.BindUser.Length == 0;
        options.BindPassword = includeSecrets ? password : "";
        options.TimeoutSeconds = int.TryParse(First("30", "timeoutSeconds"), out var timeout) ? Math.Clamp(timeout, 5, 60) : 30;
        if (string.IsNullOrWhiteSpace(options.Server) || options.Port is < 1 or > 65535)
            throw new ValidationException("La Conexión Técnica no tiene un servidor y puerto LDAP válidos.");
        if (options.AuthenticationType.Equals("Anonymous", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("La autenticación de Usuarios requiere una conexión técnica AD autenticada.");
        if (options.AuthenticationType.Equals("Basic", StringComparison.OrdinalIgnoreCase)
            && (!options.UseSsl || string.IsNullOrWhiteSpace(options.BindUser)))
            throw new ValidationException("La conexión LDAP Basic requiere LDAPS y una cuenta técnica explícita.");
        return options;
    }

    internal static async Task InvalidateSessionsAsync(SataxisDbContext db, CancellationToken token)
    {
        var row = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == RevisionKey, token);
        if (row is null)
        {
            row = new SystemParameter { Key = RevisionKey, ValueType = "String", Group = "Security", IsEditable = false,
                Description = "Versión interna de las sesiones Active Directory." };
            db.SystemParameters.Add(row);
        }
        row.Value = Guid.NewGuid().ToString("N");
        row.UpdatedAt = DateTimeOffset.UtcNow;
    }
}
