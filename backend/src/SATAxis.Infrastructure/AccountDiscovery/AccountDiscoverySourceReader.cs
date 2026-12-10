using System.Text.Json;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed class AccountDiscoverySourceReader(SataxisDbContext db, IConfigurationSecretProtector secrets,
    ExternalOperationErrorDiagnostics? externalErrors = null, SapRoleClient? sapRoles = null)
{
    internal async Task<AccountDiscoverySource> LoadAsync(long connectorId, CancellationToken cancellationToken)
    {
        var connector = await db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleOrDefaultAsync(x => x.Id == connectorId && x.Status == "Active" && !x.TechnicalConnection.IsDeleted
                && x.TechnicalConnection.Status == "Active", cancellationToken)
            ?? throw new AccountNamePolicyException("El Conector o su Conexión Técnica no están disponibles.");
        var config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (json, isConnector) in new[] { (connector.TechnicalConnection.ConfigurationJson, false), (connector.OperationalConfigurationJson, true) })
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (isConnector && OdbcConnectorTransport.IsConnectionProperty(connector.TechnicalConnection.Type, property.Name)) continue;
                config[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.GetRawText();
            }
        }
        var parameters = await db.TechnicalConnectionParameters.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId).ToArrayAsync(cancellationToken);
        foreach (var parameter in parameters) config[parameter.Key] = parameter.IsSensitive ? secrets.Unprotect(parameter.Value) : parameter.Value;
        ConnectorLdapSearchConfiguration.Apply(connector, config);
        config.TryAdd("accountSource", "Native");
        EnsureEffectiveSourceMatches(connector, config);
        var definition = ConnectorAccountIdentification.From(connector, 0);
        var identityConfig = AccountIdentitySourceConfiguration.Project(config, connector.TechnicalConnection.Type, includeSource: true);
        var connectionString = config.GetValueOrDefault("connectionString") ?? config.GetValueOrDefault("sqlConnectionString");
        if (!string.IsNullOrWhiteSpace(connectionString) && connector.TechnicalConnection.Type == TechnicalConnectionTypes.SqlServer)
        {
            _ = new SqlConnectionStringBuilder(connectionString);
            // Validar la cadena como antes. La proyección compartida ya considera
            // el destino efectivo y sus reemplazos, sin incluir credenciales.
        }
        // No almacenar configuraciones con credenciales ni incluir secretos en la huella pública.
        var revision = AccountDiscoveryInputReader.Hash(new { connector.PublicId, ConnectionId = connector.TechnicalConnection.PublicId,
            connector.TechnicalConnection.Type, definition.ExternalAccountScope, definition.ExternalAccountIdType, identityConfig });
        return new(connector, definition, config, revision);
    }

    private static void EnsureEffectiveSourceMatches(Connector connector, IReadOnlyDictionary<string, string> effective)
    {
        if (connector.TechnicalConnection.Type is not (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)) return;
        using var document = JsonDocument.Parse(connector.OperationalConfigurationJson);
        string Read(string key, string fallback = "") => document.RootElement.TryGetProperty(key, out var value) ? value.ToString() : fallback;
        var defaults = new Dictionary<string, string> { ["accountSource"] = "Native" };
        var source = Read("accountSource", "Native");
        if (source == "SqlTable")
        {
            defaults["accountTableSchema"] = "dbo"; defaults["accountTable"] = "";
            defaults["accountIdColumn"] = "Id"; defaults["accountNameColumn"] = "UserName";
        }
        else if (source != "Native")
        {
            defaults["lookupByExternalIdCommandTemplate"] = "";
            defaults["lookupByNameCommandTemplate"] = ""; defaults["accountEnumerationQuery"] = "";
        }
        if (defaults.Any(pair => Read(pair.Key, pair.Value).Trim() != effective.GetValueOrDefault(pair.Key, pair.Value).Trim()))
            throw new AccountNamePolicyException("Los parámetros de la Conexión Técnica reemplazan el origen de Cuentas definido en el Conector. Unifique la configuración antes de inferir titulares.");
    }

    internal async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateAsync(AccountDiscoverySource source,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var context = externalErrors?.UseContext(new ExternalOperationErrorContext(
            source.Connector.TechnicalConnection.Type, "Enumerar Cuentas externas", ConnectorId: source.Connector.PublicId));
        var identities = source.Connector.TechnicalConnection.Type switch
        {
            TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc => new ExternalSqlReadService(
                source.Connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc, externalErrors).EnumerateAccountIdentitiesAsync(JsonSerializer.Serialize(source.Configuration), cancellationToken),
            TechnicalConnectionTypes.ActiveDirectoryLdap => new ActiveDirectoryAccountIdentityReader(externalErrors, source.Connector.PublicId).EnumerateAsync(source.Configuration, cancellationToken),
            TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana => new SapAccountIdentityReader(sapRoles ?? new(),
                externalErrors, source.Connector.PublicId, source.Connector.TechnicalConnection.Type).EnumerateAsync(source.Configuration, cancellationToken),
            _ => throw new AccountNamePolicyException("Este tipo de Conector no admite enumeración completa de identidades; la cobertura quedó incompleta.")
        };
        await using var enumerator = identities.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool next;
            try { next = await enumerator.MoveNextAsync(); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // Los lectores pueden fallar al validar su configuración antes de obtener una respuesta nativa.
                // CaptureAsync reutiliza el diagnóstico si el adaptador ya lo conservó.
                if (externalErrors is not null)
                    await externalErrors.CaptureAsync(error, new(source.Connector.TechnicalConnection.Type,
                        "Enumerar Cuentas externas", ConnectorId: source.Connector.PublicId),
                        ExternalOperationErrorRedactor.Secrets(source.Configuration).Concat([
                            source.Configuration.GetValueOrDefault("username") ?? "",
                            source.Configuration.GetValueOrDefault("bindUser") ?? ""]));
                throw;
            }
            if (!next) yield break;
            yield return enumerator.Current;
        }
    }

    internal Task<bool> VerifyAsync(AccountDiscoverySource source, EnumeratedAccountIdentity identity, CancellationToken cancellationToken)
        => source.Connector.TechnicalConnection.Type switch
        {
            TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc => new ExternalSqlReadService(
                source.Connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc, externalErrors).VerifyEnumeratedIdentityAsync(
                source.Configuration, source.Identification.LookupByExternalIdCommandTemplate,
                source.Identification.ExternalAccountIdType, identity, cancellationToken),
            TechnicalConnectionTypes.ActiveDirectoryLdap => new ActiveDirectoryAccountIdentityReader(externalErrors, source.Connector.PublicId).VerifyAsync(source.Configuration, identity, cancellationToken),
            TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana => new SapAccountIdentityReader(sapRoles ?? new()).VerifyAsync(source.Configuration, identity, cancellationToken),
            _ => Task.FromResult(false)
        };

    internal ActiveDirectoryAccountIdentityVerificationSession? CreateVerificationSession(
        AccountDiscoverySource source, CancellationToken cancellationToken)
        => source.Connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
            ? new(source.Configuration, externalErrors, source.Connector.PublicId, cancellationToken) : null;

    internal async Task<AccountIdentityVerification> VerifyWithEvidenceAsync(AccountDiscoverySource source,
        EnumeratedAccountIdentity identity, CancellationToken cancellationToken) => source.Connector.TechnicalConnection.Type switch
        {
            TechnicalConnectionTypes.ActiveDirectoryLdap => await new ActiveDirectoryAccountIdentityReader(externalErrors, source.Connector.PublicId)
                .VerifyWithEvidenceAsync(source.Configuration, identity, cancellationToken),
            _ => new(await VerifyAsync(source, identity, cancellationToken))
        };
}
