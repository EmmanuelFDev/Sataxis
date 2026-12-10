using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private const string SavedDirectoryConnectionParameter = "TestData.Demo.DirectoryConnectionProtected";
    private const string TestDirectoryConnectionCode = "AD_NOVA_CONNECTION";
    private const string SavedSqlConnectionParameter = "TestData.Demo.SqlConnectionProtected";
    private const string TestSqlConnectionCode = "SATAXIS-TEST-CONN-COMM-SQL-CONNECTION";

    private static readonly TestTechnicalConnectionProfile DirectoryConnectionProfile = new(
        TestDirectoryConnectionCode,
        SavedDirectoryConnectionParameter,
        "TestData:Demo:DirectoryConnectionProfilePath",
        "SATAXIS_DEMO_DIRECTORY_PROFILE_PATH",
        "AD");

    private static readonly TestTechnicalConnectionProfile SqlConnectionProfile = new(
        TestSqlConnectionCode,
        SavedSqlConnectionParameter,
        "TestData:Demo:SqlConnectionProfilePath",
        "SATAXIS_DEMO_SQL_CONNECTION_PROFILE_PATH",
        "SQL Server");

    private static readonly TestTechnicalConnectionProfile SatControlStageConnectionProfile = new(
        "SQL_SAT_CONTROL_STAGE_CONNECTION",
        "TestData.Demo.SatControlStageConnectionProtected",
        "TestData:Demo:SatControlStageConnectionProfilePath",
        "SATAXIS_DEMO_SATCS_CONNECTION_PROFILE_PATH",
        "SQL Server de SAT Control Stage");

    private static readonly TestTechnicalConnectionProfile SoftwareSecurityConnectionProfile = new(
        SoftwareSecurityCode,
        "TestData.Demo.SoftwareSecurityConnectionProtected",
        "TestData:Demo:SoftwareSecurityConnectionProfilePath",
        "SATAXIS_DEMO_SOFTWARESECURITY_CONNECTION_PROFILE_PATH",
        "SQL Server de SoftwareSecurity");

    // Ambos sets usan el mismo IDES y conservan el destino RFC completo.
    private static readonly TestTechnicalConnectionProfile SapConnectionProfile = new(
        SapConnectionCode, "TestDataSapConnectionProtected",
        "TestData:SapConnectionProfilePath", "SATAXIS_TEST_SAP_CONNECTION_PROFILE_PATH", "SAP Roles");

    private static readonly TestTechnicalConnectionProfile[] TestTechnicalConnectionProfiles =
    [
        DirectoryConnectionProfile,
        SqlConnectionProfile,
        SatControlStageConnectionProfile,
        SoftwareSecurityConnectionProfile,
        SapConnectionProfile
    ];

    private async Task PreserveTestTechnicalConnectionsAsync(
        TestDataManifest manifest,
        CancellationToken cancellationToken)
    {
        await TrackExistingSoftwareSecurityDefinitionAsync(manifest, cancellationToken);
        await TrackExistingSapDefinitionAsync(manifest, cancellationToken);
        foreach (var profile in TestTechnicalConnectionProfiles)
        {
            await PreserveTestTechnicalConnectionAsync(manifest, profile, cancellationToken);
        }
    }

    private async Task PreserveTestTechnicalConnectionAsync(
        TestDataManifest manifest,
        TestTechnicalConnectionProfile profile,
        CancellationToken cancellationToken)
    {
        var managedIds = manifest.Get<TechnicalConnection>();
        var connection = await _db.TechnicalConnections
            .SingleOrDefaultAsync(
                x => managedIds.Contains(x.Id) && x.Code == profile.ConnectionCode,
                cancellationToken);
        if (connection is null)
        {
            return;
        }

        // Normalizar también el escenario creado antes de proteger los secretos.
        // No descifrar ni emitir valores al construir respuestas operativas.
        var console = new TechnicalConnectionConsoleApplicationService(_db, _configurationSecrets, _audit);
        await console.ProtectStoredConfigurationAsync(connection, cancellationToken);
        var parameterRows = await _db.TechnicalConnectionParameters.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connection.Id)
            .ToArrayAsync(cancellationToken);
        foreach (var row in parameterRows)
        {
            manifest.Add(row);
        }
        if (!parameterRows.Any(x => x.IsSensitive && !string.IsNullOrWhiteSpace(x.Value)))
        {
            return;
        }
        var parameters = parameterRows
            .Select(x => new SavedTechnicalConnectionParameter(
                x.Key,
                x.Value,
                x.ValueType,
                x.IsSensitive,
                x.Description))
            .ToArray();
        var saved = new SavedTechnicalConnection(connection.Type, connection.ConfigurationJson, parameters);
        var parameter = await _db.SystemParameters.SingleOrDefaultAsync(
            x => x.Key == profile.SystemParameterKey,
            cancellationToken);
        if (parameter is null)
        {
            parameter = new SystemParameter
            {
                Key = profile.SystemParameterKey,
                Group = "TestData",
                Description = $"Configuración protegida de {profile.DisplayName} conservada entre cargas del escenario local.",
                IsEditable = false
            };
            _db.SystemParameters.Add(parameter);
        }
        parameter.Value = _configurationSecrets.Protect(JsonSerializer.Serialize(saved));
        parameter.ValueType = "Protected";
        parameter.IsSensitive = true;
        // Configuración de instalación: no pertenece al manifiesto que se elimina.
        await _db.SaveChangesAsync(cancellationToken);
        var profilePath = GetTestTechnicalConnectionProfilePath(profile);
        if (profilePath is not null)
        {
            // El archivo y su carpeta los prepara el administrador con ACL restrictiva.
            // No crear carpetas ni adoptar rutas por defecto en instalaciones productivas.
            var temporaryPath = profilePath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllTextAsync(temporaryPath, parameter.Value, cancellationToken);
                File.Move(temporaryPath, profilePath, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private async Task ApplySavedTestDirectoryConnectionAsync(
        TestDataManifest manifest, TechnicalConnection connection, CancellationToken cancellationToken)
    {
        await ApplySavedTestTechnicalConnectionAsync(
            manifest,
            connection,
            DirectoryConnectionProfile,
            cancellationToken);
    }

    private async Task ApplySavedTestSqlConnectionAsync(
        TestDataManifest manifest, TechnicalConnection connection, CancellationToken cancellationToken)
    {
        await ApplySavedTestTechnicalConnectionAsync(
            manifest,
            connection,
            SqlConnectionProfile,
            cancellationToken);
    }

    private async Task ApplySavedTestTechnicalConnectionAsync(
        TestDataManifest manifest,
        TechnicalConnection connection,
        TestTechnicalConnectionProfile profile,
        CancellationToken cancellationToken)
    {
        var parameter = await _db.SystemParameters.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Key == profile.SystemParameterKey, cancellationToken);
        var protectedValue = parameter?.Value;
        var inheritedAuthentication = false;
        if (parameter is null && GetTestTechnicalConnectionProfilePath(profile) is { } profilePath)
        {
            protectedValue = await File.ReadAllTextAsync(profilePath, cancellationToken);
        }
        if (protectedValue is null && profile != SapConnectionProfile)
        {
            inheritedAuthentication = true;
            // La primera carga puede heredar autenticación protegida del default.
            // Su destino/configuración de identidad nunca sustituye la definición de Demo.
            var sourceProfile = DefaultAuthenticationProfile(profile);
            var sourceParameter = await _db.SystemParameters.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Key == sourceProfile.SystemParameterKey, cancellationToken);
            if (sourceParameter is { IsSensitive: false })
                throw new InvalidOperationException("El perfil de autenticación del default no está protegido. Revíselo antes de cargar Demo.");
            protectedValue = sourceParameter?.Value;
            if (protectedValue is null && GetTestTechnicalConnectionProfilePath(sourceProfile) is { } sourcePath)
                protectedValue = await File.ReadAllTextAsync(sourcePath, cancellationToken);
        }
        if (protectedValue is null)
        {
            return;
        }
        if (parameter is { IsSensitive: false } || !_configurationSecrets.IsProtected(protectedValue))
        {
            throw new InvalidOperationException(
                $"La configuración conservada de {profile.DisplayName} no está protegida. Revise la configuración antes de cargar el escenario.");
        }
        SavedTechnicalConnection saved;
        try
        {
            saved = JsonSerializer.Deserialize<SavedTechnicalConnection>(_configurationSecrets.Unprotect(protectedValue))
                ?? throw new JsonException();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"No se pudo leer la configuración protegida de {profile.DisplayName}. Revise las claves de protección de la instalación.");
        }
        // No transportar credenciales a un tipo de plataforma diferente.
        if (!string.Equals(connection.Type, saved.Type, StringComparison.Ordinal))
        {
            return;
        }
        // El nombre declarado por el set no permite reutilizar la contraseña de otro usuario.
        if (profile == SapConnectionProfile)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var json = JsonDocument.Parse(saved.ConfigurationJson);
            foreach (var property in json.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.String)
                    values[property.Name] = property.Value.GetString() ?? "";
            foreach (var item in saved.Parameters)
                if (item.Key.Equals("username", StringComparison.OrdinalIgnoreCase)
                    || item.Key.Equals("user", StringComparison.OrdinalIgnoreCase)
                    || item.Key.Equals("bindUser", StringComparison.OrdinalIgnoreCase))
                    values[item.Key] = item.IsSensitive ? _configurationSecrets.Unprotect(item.Value) : item.Value;
            var username = new[] { "username", "user", "bindUser" }
                .Select(key => values.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (!string.Equals(username?.Trim(), SapServiceAccountName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    "El perfil SAP conservado no corresponde a SVC_SATAXIS. Configure esa cuenta y su contraseña protegida en la Conexión SAP antes de recargar el set; no se reutilizó la credencial anterior.");
        }

        // El perfil aporta autenticación; Demo define las propiedades declaradas,
        // incluyendo destino, filtros y ámbito. Evitar que una configuración PR1
        // restaurada vuelva a introducir nombres que pertenecen al otro set.
        var declaredConfiguration = JsonNode.Parse(connection.ConfigurationJson,
            new JsonNodeOptions { PropertyNameCaseInsensitive = true })!.AsObject();
        var restoredConfiguration = JsonNode.Parse(saved.ConfigurationJson,
            new JsonNodeOptions { PropertyNameCaseInsensitive = true })!.AsObject();
        if (inheritedAuthentication)
        {
            var authentication = new JsonObject(new JsonNodeOptions { PropertyNameCaseInsensitive = true });
            foreach (var property in restoredConfiguration)
                if (IsAuthenticationProperty(property.Key))
                    authentication[property.Key] = property.Value?.DeepClone();
            restoredConfiguration = authentication;
        }
        // SAP comparte destino y perfil con default: restaurar el modo completo
        // evita combinar servidor directo con parámetros de balanceo.
        if (profile != SapConnectionProfile)
            foreach (var property in declaredConfiguration)
                if (!IsAuthenticationProperty(property.Key) || !restoredConfiguration.ContainsKey(property.Key))
                    restoredConfiguration[property.Key] = property.Value?.DeepClone();
        connection.ConfigurationJson = restoredConfiguration.ToJsonString();
        foreach (var item in saved.Parameters)
        {
            if (profile != SapConnectionProfile && !IsAuthenticationProperty(item.Key))
            {
                continue;
            }
            await AddAndTrackAsync(manifest, new TechnicalConnectionParameter
            {
                TechnicalConnectionId = connection.Id,
                Key = item.Key,
                Value = item.Value,
                ValueType = item.ValueType,
                IsSensitive = item.IsSensitive,
                Description = item.Description
            }, cancellationToken);
        }
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static bool IsAuthenticationProperty(string key)
        => key.Equals("username", StringComparison.OrdinalIgnoreCase)
            || key.Equals("password", StringComparison.OrdinalIgnoreCase)
            || key.Equals("credentialSource", StringComparison.OrdinalIgnoreCase)
            || key.Equals("sqlIntegratedSecurity", StringComparison.OrdinalIgnoreCase);

    private static TestTechnicalConnectionProfile DefaultAuthenticationProfile(TestTechnicalConnectionProfile profile)
    {
        if (profile == DirectoryConnectionProfile)
            return new(profile.ConnectionCode, "TestDataDirectoryConnectionProtected",
                "TestData:DirectoryConnectionProfilePath", "SATAXIS_TEST_DIRECTORY_PROFILE_PATH", profile.DisplayName);
        if (profile == SqlConnectionProfile)
            return new(profile.ConnectionCode, "TestDataSqlConnectionProtected",
                "TestData:SqlConnectionProfilePath", "SATAXIS_TEST_SQL_CONNECTION_PROFILE_PATH", profile.DisplayName);
        if (profile == SatControlStageConnectionProfile)
            return new(profile.ConnectionCode, "TestDataSatControlStageConnectionProtected",
                "TestData:SatControlStageConnectionProfilePath", "SATAXIS_TEST_SATCS_CONNECTION_PROFILE_PATH", profile.DisplayName);
        if (profile == SoftwareSecurityConnectionProfile)
            return new(profile.ConnectionCode, "TestDataSoftwareSecurityConnectionProtected",
                "TestData:SoftwareSecurityConnectionProfilePath", "SATAXIS_TEST_SOFTWARESECURITY_CONNECTION_PROFILE_PATH", profile.DisplayName);
        throw new InvalidOperationException("No existe un perfil de autenticación del default para esa Conexión de Demo.");
    }

    private string? GetTestTechnicalConnectionProfilePath(TestTechnicalConnectionProfile profile)
    {
        var path = _configuration[profile.ConfigurationKey]
            ?? Environment.GetEnvironmentVariable(profile.EnvironmentVariable)
            ?? (OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable(profile.EnvironmentVariable, EnvironmentVariableTarget.Machine)
                : null);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new InvalidOperationException(
                $"El perfil local de {profile.DisplayName} para datos de prueba debe señalar un archivo protegido existente mediante una ruta absoluta.");
        }
        return path;
    }

    private sealed record TestTechnicalConnectionProfile(
        string ConnectionCode,
        string SystemParameterKey,
        string ConfigurationKey,
        string EnvironmentVariable,
        string DisplayName);

    private sealed record SavedTechnicalConnection(
        string Type,
        string ConfigurationJson,
        SavedTechnicalConnectionParameter[] Parameters);

    private sealed record SavedTechnicalConnectionParameter(
        string Key,
        string Value,
        string ValueType,
        bool IsSensitive,
        string Description);
}
