using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalConnectionConsoleApplicationService : ITechnicalConnectionConsoleApplicationService
{
    private const string SecretPlaceholder = "[CONFIGURED]";
    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "bindPassword", "credentialPassword", "clientSecret", "secret",
        "token", "accessToken", "refreshToken", "apiKey", "authorization",
        "connectionString", "sqlConnectionString", "odbcConnectionString", "as400Dsn", "dsn",
        "pwd", "passwd", "privateKey", "accessKey"
    };

    private static readonly HashSet<string> StructuralKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "code", "name", "type", "technicalPlatformId", "status", "description", "configurationJson", "credentials", "operationReason"
    };

    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;
    private readonly IConfigurationSecretProtector _secrets;
    private readonly SATAxis.Application.Abstractions.IAuditWriter _audit;
    private readonly ICurrentSysUserService? _currentUser;
    private readonly IExternalDirectoryConnectionProbe _directoryProbe;
    private readonly IResourcePermissionEvaluator? _permissions;

    public TechnicalConnectionConsoleApplicationService(
        SataxisDbContext db,
        IConfigurationSecretProtector secrets,
        SATAxis.Application.Abstractions.IAuditWriter audit,
        ICurrentSysUserService? currentUser = null,
        IExternalDirectoryConnectionProbe? directoryProbe = null,
        IAccessChangeTaskApplicationService? modelTasks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _modelTasks = modelTasks;
        _secrets = secrets;
        _audit = audit;
        _currentUser = currentUser;
        _directoryProbe = directoryProbe ?? new ExternalDirectoryConnectionProbe();
        _permissions = permissions;
    }

    public async Task<object> GetOperationalListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 1000);
        var query = _db.TechnicalConnections.IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            rows.ToDictionary(connection => connection.Id, connection => connection.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(TechnicalConnection),
            rows.ToDictionary(item => item.Id, item => item.PublicId), governedOperations, cancellationToken);
        var items = new List<object>(rows.Count);
        var directory = await ExternalDirectoryConfiguration.ReadStateAsync(_db, cancellationToken);
        foreach (var row in rows)
        {
            items.Add(await ToDtoAsync(
                row,
                cancellationToken,
                governedOperations.GetValueOrDefault(row.Id) ?? [], directory, pendingOperations.GetValueOrDefault(row.Id) ?? []));
        }
        return new { items, total, page, pageSize };
    }

    public async Task<object?> GetOperationalDetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var connection = await _db.TechnicalConnections.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        return connection is null ? null : await ToDtoAsync(connection, cancellationToken);
    }

    public Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    ) => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<TechnicalConnection>(
        _db,
        ModelActionExecutionPolicies.TechnicalConnectionEntityType,
        cancellationToken);

    private async Task<UseCaseResponse> CreateCoreAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    )
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(TechnicalConnection), ExecutionOperationTypes.Create)], false, cancellationToken);
        string? reason;
        try { reason = OperationReasonRules.NormalizeAndValidate(OperationReasonRules.ReadMetadata(payload), requirements.EffectiveMode); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        var code = GetString(payload, "code")?.Trim();
        var name = GetString(payload, "name")?.Trim();
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
        {
            return UseCaseResponse.BadRequest("Código y nombre son obligatorios.");
        }

        var type = (GetString(payload, "type") ?? TechnicalConnectionTypes.GenericRestApi).Trim();
        var technicalPlatformId = await ResolveTechnicalPlatformIdAsync(payload, cancellationToken);
        if (!technicalPlatformId.HasValue)
        {
            return UseCaseResponse.BadRequest("Debe seleccionar una Plataforma Técnica válida para guardar la Conexión Técnica.");
        }
        if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(TechnicalPlatform), technicalPlatformId.Value, cancellationToken))
            return UseCaseResponse.Conflict("La Plataforma Técnica tiene una eliminación pendiente.");

        var connection = new TechnicalConnection
        {
            PublicId = Guid.NewGuid(),
            Code = code,
            Name = name,
            Type = type,
            TechnicalPlatformId = technicalPlatformId.Value,
            Status = (GetString(payload, "status") ?? "Active").Trim(),
            Description = GetString(payload, "description") ?? string.Empty
        };
        var secrets = ApplyConfiguration(connection, payload);
        if (payload.TryGetProperty("credentials", out var credentialPayload))
        {
            var credentials = credentialPayload.Deserialize<Dictionary<string, string>>(ConsoleUpdateExecution.Json) ?? [];
            var credentialRequest = new ReplaceTechnicalConnectionCredentialsRequest { Values = credentials };
            if (credentialRequest.Validate(new(credentialRequest)).Any())
                return UseCaseResponse.BadRequest("Las credenciales contienen propiedades o valores no admitidos.");
            foreach (var pair in credentials)
            {
                if (secrets.TryGetValue(pair.Key, out var existing) && existing != pair.Value)
                    return UseCaseResponse.BadRequest("La misma credencial contiene dos valores diferentes.");
                secrets[pair.Key] = pair.Value;
            }
        }
        if (type == TechnicalConnectionTypes.GenericOdbc
            && ValidateOdbcCredentials(ReadConfig(connection.ConfigurationJson), secrets) is { } invalidOdbc)
            return invalidOdbc;
        if (await _db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.Code == connection.Code, cancellationToken))
            return UseCaseResponse.Conflict("Ya existe una Conexión Técnica con ese código, incluso como alta pendiente.");
        var proposedStatus = connection.Status;
        var required = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(TechnicalConnection),
            secrets.Count > 0 ? [ExecutionOperationTypes.Create, ExecutionOperationTypes.RotateCredentials] : [ExecutionOperationTypes.Create],
            cancellationToken);
        connection.CreationPending = await TechnicalConfigurationModelCommand.RequiresGovernanceAsync(_db, nameof(TechnicalConnection), [ExecutionOperationTypes.Create], cancellationToken);
        if (connection.CreationPending) connection.Status = "Inactive";
        _db.TechnicalConnections.Add(connection);
        await _db.SaveChangesAsync(cancellationToken);
        await _db.Entry(connection).Reference(x => x.TechnicalPlatform).LoadAsync(cancellationToken);
        var definitionNode = JsonSerializer.SerializeToNode(ToPut(connection), ConsoleUpdateExecution.Json)!;
        definitionNode["status"] = proposedStatus;
        var definition = WithCredentials(definitionNode.Deserialize<PutTechnicalConnectionRequest>(ConsoleUpdateExecution.Json)!,
            secrets.Keys.ToDictionary(key => key, _ => "[REPLACEMENT_PENDING]"));
        ConsoleUpdateExecution.Validate(WithCredentials(definition, secrets), connection.RowVersion);
        if (connection.CreationPending)
        {
            var protectedCredentials = secrets.Count == 0 ? null : _secrets.Protect(JsonSerializer.Serialize(secrets));
            return await TechnicalConfigurationModelCommand.PrepareAsync(_db, _modelTasks, _audit, connection, ModelOperationVariant,
                null, TechnicalConnectionDefinition.From(definition), null, [ExecutionOperationTypes.Create],
                await ModelContextAsync(connection.Id, connection.PublicId, connection.TechnicalPlatformId, protectedCredentials, cancellationToken),
                await ToDtoAsync(connection, cancellationToken), cancellationToken, protectedCredentials, reason,
                requiredPermissions: required);
        }
        await UpsertSecretsAsync(connection.Id, secrets, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync("Create", nameof(TechnicalConnection), connection.PublicId, null,
            new { connection.Code, connection.Name, connection.Type }, cancellationToken: cancellationToken,
            justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
            module: "Conectores", category: "Configuración", message: "Se creó la Conexión Técnica.");
        await FormalCatalogNotice.CaptureAsync(_db, connection, [ExecutionOperationTypes.Create], [], cancellationToken,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, connection, cancellationToken), cancellationToken));
        return UseCaseResponse.Ok(await ToDtoAsync(connection, cancellationToken));
    }

    private Dictionary<string, string> ApplyConfiguration(
        TechnicalConnection connection,
        JsonElement payload
    )
    {
        var config = ReadConfig(connection.ConfigurationJson);
        foreach (var pair in ReadPayloadConfiguration(payload))
        {
            if (IsSensitive(pair.Key) && IsSecretPlaceholder(ToText(pair.Value)))
            {
                continue;
            }
            config[pair.Key] = pair.Value;
        }
        foreach (var property in payload.EnumerateObject())
        {
            if (!StructuralKeys.Contains(property.Name))
            {
                if (IsSensitive(property.Name) && IsSecretPlaceholder(ToText(property.Value)))
                {
                    continue;
                }
                config[property.Name] = ToObject(property.Value);
            }
        }

        var secretValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in config.Keys.Where(IsSensitive).ToArray())
        {
            var value = ToText(config[key]);
            config.Remove(key);
            if (!IsSecretPlaceholder(value))
            {
                secretValues[key] = value;
            }
        }
        connection.ConfigurationJson = JsonSerializer.Serialize(config);
        return secretValues;
    }

    private async Task UpsertSecretsAsync(
        long technicalConnectionId,
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken
    )
    {
        if (values.Count == 0)
        {
            return;
        }
        var rows = await _db.TechnicalConnectionParameters.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == technicalConnectionId)
            .ToListAsync(cancellationToken);
        foreach (var pair in values)
        {
            var row = rows.FirstOrDefault(x => x.Key.Equals(pair.Key, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                row = new TechnicalConnectionParameter
                {
                    TechnicalConnectionId = technicalConnectionId,
                    Key = pair.Key,
                    IsSensitive = true,
                    ValueType = "Secret",
                    Description = "Secreto protegido de la Conexión Técnica."
                };
                rows.Add(row);
                _db.TechnicalConnectionParameters.Add(row);
            }
            row.Value = _secrets.Protect(pair.Value);
            row.IsSensitive = true;
            row.ValueType = "Secret";
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    private async Task<object> ToDtoAsync(
        TechnicalConnection connection,
        CancellationToken cancellationToken,
        IReadOnlyList<GovernedOperationSummaryDto>? governedOperations = null,
        ExternalDirectoryState? directory = null,
        IReadOnlyList<GovernedOperationSummaryDto>? pendingOperations = null
    )
    {
        var platform = await _db.TechnicalPlatforms.AsNoTracking()
            .Where(x => x.Id == connection.TechnicalPlatformId)
            .Select(x => new { x.PublicId, x.Code, x.Name })
            .SingleAsync(cancellationToken);
        var secretKeys = await _db.TechnicalConnectionParameters.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connection.Id && x.IsSensitive)
            .Select(x => x.Key)
            .ToListAsync(cancellationToken);
        var configuredKeys = new HashSet<string>(secretKeys, StringComparer.OrdinalIgnoreCase);
        var safeConfiguration = SanitizeConfiguration(
            JsonSerializer.SerializeToElement(ReadConfig(connection.ConfigurationJson)), configuredKeys);
        var connectorCount = await _db.Connectors.AsNoTracking().CountAsync(x => x.TechnicalConnectionId == connection.Id, cancellationToken);
        governedOperations ??= (await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            new Dictionary<long, Guid> { [connection.Id] = connection.PublicId },
            cancellationToken)).GetValueOrDefault(connection.Id) ?? [];
        pendingOperations ??= (await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(TechnicalConnection),
            new Dictionary<long, Guid> { [connection.Id] = connection.PublicId },
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [connection.Id] = governedOperations }, cancellationToken))
            .GetValueOrDefault(connection.Id) ?? [];
        var pendingDeletion = governedOperations.FirstOrDefault(operation =>
            operation.OperationType == ExecutionOperationTypes.Delete
            && (operation.BlocksEntityOperations));
        directory ??= await ExternalDirectoryConfiguration.ReadStateAsync(_db, cancellationToken);
        return new
        {
            id = connection.PublicId,
            rowVersion = Convert.ToBase64String(connection.RowVersion),
            connection.Code,
            connection.Name,
            connection.Type,
            technicalPlatformId = platform.PublicId,
            technicalPlatformCode = platform.Code,
            technicalPlatformName = platform.Name,
            connection.Status,
            connection.CreationPending,
            connection.CreatedAt,
            connection.UpdatedAt,
            connection.Description,
            ConfigurationJson = JsonSerializer.Serialize(safeConfiguration),
            configuration = TechnicalConnectionUpdateConfiguration.Project(connection.Type, JsonSerializer.Serialize(safeConfiguration)),
            connectorCount,
            usedForAuthentication = directory.ConnectionId == connection.PublicId,
            authenticationEnabled = directory.ConnectionId == connection.PublicId && directory.Enabled,
            deletionPending = pendingDeletion is not null,
            deletionTaskId = pendingDeletion?.TaskId,
            governedOperations,
            pendingOperations,
            secretState = new { configured = configuredKeys.Count > 0, keys = configuredKeys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray() }
        };
    }

    private static object? SanitizeConfiguration(JsonElement value, HashSet<string> configuredKeys)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var safe = new Dictionary<string, object?>();
            foreach (var property in value.EnumerateObject())
            {
                if (IsSensitive(property.Name) || configuredKeys.Contains(property.Name))
                {
                    if (!IsSecretPlaceholder(ToText(property.Value)))
                    {
                        configuredKeys.Add(property.Name);
                    }
                    continue;
                }
                safe[property.Name] = SanitizeConfiguration(property.Value, configuredKeys);
            }
            return safe;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            return value.EnumerateArray().Select(item => SanitizeConfiguration(item, configuredKeys)).ToArray();
        }
        // También limpiar objetos JSON embebidos como texto, sin cambiar el tipo del contrato.
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            if (text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('['))
            {
                try
                {
                    using var embedded = JsonDocument.Parse(text);
                    return JsonSerializer.Serialize(SanitizeConfiguration(embedded.RootElement, configuredKeys));
                }
                catch (JsonException)
                {
                    // Un JSON incompleto no es una configuración segura para devolver.
                    return "[REDACTED]";
                }
            }
        }
        return value.Clone();
    }

    private static bool IsSecretPlaceholder(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            || value.Equals(SecretPlaceholder, StringComparison.OrdinalIgnoreCase)
            || value.Equals("[REDACTED]", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<long?> ResolveTechnicalPlatformIdAsync(
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        var value = GetString(payload, "technicalPlatformId");
        if (Guid.TryParse(value, out var publicId))
        {
            return await _db.TechnicalPlatforms.Where(x => x.PublicId == publicId && !x.IsDeleted && !x.CreationPending).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
        }
        return null;
    }

    private static Dictionary<string, object?> ReadPayloadConfiguration(
        JsonElement payload
    )
    {
        if (!payload.TryGetProperty("configurationJson", out var value))
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
        try
        {
            var json = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            return ReadConfig(json);
        }
        catch (JsonException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static Dictionary<string, object?> ReadConfig(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, object?>>(json);
            return parsed is null ? new(StringComparer.OrdinalIgnoreCase) : new(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static bool IsSensitive(
        string key
    )
    {
        return SensitiveKeys.Contains(key)
           || key.EndsWith("Password", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Secret", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Token", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("ApiKey", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("ConnectionString", StringComparison.OrdinalIgnoreCase);
    }

    private static string ToText(
        object? value
    )
    {
        return value switch
    {
        null => string.Empty,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
    };
    }

    private static object? ToObject(
        JsonElement value
    )
    {
        return value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => JsonSerializer.Deserialize<object[]>(value.GetRawText()),
        JsonValueKind.Object => JsonSerializer.Deserialize<Dictionary<string, object?>>(value.GetRawText()),
        _ => null
    };
    }

    private static string? GetString(
        JsonElement payload,
        string name
    )
    {
        return payload.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString()
            : null;
    }
}
