using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.DirectoryServices.Protocols;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorConsoleApplicationService : IConnectorConsoleApplicationService
{
    private const string SecretPlaceholder = "[CONFIGURED]";
    private static readonly HashSet<string> SensitiveConfigurationKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "bindPassword", "credentialPassword", "clientSecret", "secret",
        "token", "accessToken", "refreshToken", "apiKey", "authorization",
        "connectionString", "sqlConnectionString", "odbcConnectionString", "as400Dsn", "dsn"
    };

    private static readonly HashSet<string> StructuralPayloadKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "technicalConnectionId", "configurationJson", "operationalConfigurationJson",
        "code", "name", "status", "description", "readOnlyMode", "supportsRemediation", "technicalOwnerPersonId", "operationReason"
    };

    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService? _modelTasks;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly IExternalSqlReadService _externalSql;
    private readonly IConfigurationSecretProtector _secrets;
    private readonly SATAxis.Application.Abstractions.IAuditWriter _audit;
    private readonly IConnectorCaptureService? _capture;
    private readonly SATAxis.Application.Abstractions.IExecutionQueueService? _retentionQueue;
    private readonly SATAxis.Application.Abstractions.IResourcePermissionEvaluator? _permissions;

    public ConnectorConsoleApplicationService(
        SataxisDbContext db,
        IExternalSqlReadService externalSql,
        IConfigurationSecretProtector secrets,
        SATAxis.Application.Abstractions.IAuditWriter audit,
        SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyValidator? accountNamePolicies = null,
        ExternalOperationErrorDiagnostics? externalErrors = null,
        IConnectorCaptureService? capture = null,
        IAccessChangeTaskApplicationService? modelTasks = null,
        SATAxis.Application.Abstractions.IExecutionQueueService? retentionQueue = null,
        SATAxis.Application.Abstractions.IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _modelTasks = modelTasks;
        _externalErrors = externalErrors;
        _externalSql = externalSql;
        _secrets = secrets;
        _audit = audit;
        _capture = capture;
        _retentionQueue = retentionQueue;
        _permissions = permissions;
        _accountNamePolicies = accountNamePolicies ?? new SATAxis.Infrastructure.AccountDiscovery.AccountNamePolicyValidator();
    }

    public async Task<object> GetOperationalListAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 1000);
        var query = All<Connector>().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id);
        var total = await query.CountAsync(cancellationToken);
        var connectors = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ConnectorEntityType,
            connectors.ToDictionary(connector => connector.Id, connector => connector.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(Connector),
            connectors.ToDictionary(item => item.Id, item => item.PublicId), governedOperations, cancellationToken);
        var items = new List<object>(connectors.Count);
        foreach (var connector in connectors)
        {
            items.Add(await ToConnectorDtoAsync(
                connector,
                cancellationToken,
                governedOperations.GetValueOrDefault(connector.Id) ?? [], pendingOperations.GetValueOrDefault(connector.Id) ?? []));
        }
        return new { items, total, page, pageSize };
    }

    public async Task<object?> GetOperationalDetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var connector = await All<Connector>().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        return connector is null ? null : await ToConnectorDtoAsync(connector, cancellationToken);
    }

    public Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    ) => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<Connector>(
        _db,
        ModelActionExecutionPolicies.ConnectorEntityType,
        cancellationToken);

    private async Task<UseCaseResponse> CreateCoreAsync(
        JsonElement payload,
        CancellationToken cancellationToken = default
    )
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(Connector), ExecutionOperationTypes.Create)], false, cancellationToken);
        string? reason;
        try { reason = OperationReasonRules.NormalizeAndValidate(OperationReasonRules.ReadMetadata(payload), requirements.EffectiveMode); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        var technicalConnectionId = await ResolveTechnicalConnectionIdAsync(payload, cancellationToken);
        if (!technicalConnectionId.HasValue)
        {
            return UseCaseResponse.BadRequest("Debe seleccionar una Conexión Técnica válida para guardar el Conector.");
        }
        var connector = new Connector
        {
            PublicId = Guid.NewGuid(),
            Code = (GetString(payload, "code") ?? ("CONN-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss"))).Trim(),
            Name = (GetString(payload, "name") ?? "Nuevo conector").Trim(),
            TechnicalConnectionId = technicalConnectionId.Value,
            Status = (GetString(payload, "status") ?? "Active").Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            IsDeleted = false
        };
        ApplyPayload(connector, payload);
        var ownerValue = GetString(payload, "technicalOwnerPersonId");
        if (!string.IsNullOrWhiteSpace(ownerValue))
        {
            if (!Guid.TryParse(ownerValue, out var ownerId)) return UseCaseResponse.BadRequest("El responsable técnico no es válido.");
            var owner = await _db.Persons.SingleOrDefaultAsync(person => person.PublicId == ownerId, cancellationToken);
            if (owner is null) return UseCaseResponse.BadRequest("La Persona responsable técnico no existe.");
            connector.TechnicalOwnerPerson = owner;
            connector.TechnicalOwnerPersonId = owner.Id;
        }
        var connection = await _db.TechnicalConnections.SingleAsync(value => value.Id == technicalConnectionId.Value, cancellationToken);
        var connectorConfiguration = ToPut(connector, connection.PublicId, connection,
            await LoadLegacyLdapBaseDnAsync(connection, cancellationToken)).Configuration;
        var configurationError = ConnectorAccountConfigurationValidator.Validate(connection.Type, connectorConfiguration);
        if (configurationError is not null) return UseCaseResponse.BadRequest(configurationError);
        if (await ValidateAccountPolicyAsync(connectorConfiguration, cancellationToken) is { } policyError)
            return UseCaseResponse.BadRequest(policyError);
        var initialConfiguration = ReadConfig(connector.OperationalConfigurationJson);
        if (connection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            initialConfiguration["baseDn"] = connectorConfiguration.BaseDn;
            initialConfiguration["userFilter"] = ConnectorLdapSearchConfiguration.UserFilter;
        }
        initialConfiguration["accountNamePolicyRevision"] = Guid.NewGuid().ToString("N");
        var nativeOperations = JsonSerializer.SerializeToElement(initialConfiguration).TryGetProperty("nativeOperations", out var native)
            ? native.Deserialize<PutConnectorOperationRequest[]>(ConsoleUpdateExecution.Json) ?? [] : [];
        var required = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(Connector),
            nativeOperations.Length > 0 ? [ExecutionOperationTypes.Create, "ConfigureOperations"] : [ExecutionOperationTypes.Create],
            cancellationToken);
        initialConfiguration.Remove("nativeOperations");
        initialConfiguration.Remove("nativeOperationsReason");
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(initialConfiguration);
        var operationService = new ConnectorOperationConfigurationService(_db, _audit);
        operationService.ValidateModelOperations(connection.Type, nativeOperations);
        if (await _db.Connectors.IgnoreQueryFilters().AnyAsync(x => x.Code == connector.Code, cancellationToken))
            return UseCaseResponse.Conflict("Ya existe un Conector con ese código, incluso como alta pendiente.");
        var proposedStatus = connector.Status;
        connector.CreationPending = await TechnicalConfigurationModelCommand.RequiresGovernanceAsync(_db, nameof(Connector), [ExecutionOperationTypes.Create], cancellationToken);
        if (connector.CreationPending) connector.Status = "Inactive";
        _db.Connectors.Add(connector);
        await _db.SaveChangesAsync(cancellationToken);
        var definitionNode = JsonSerializer.SerializeToNode(ToPut(connector, connection.PublicId, connection), ConsoleUpdateExecution.Json)!;
        definitionNode["status"] = proposedStatus;
        var definition = WithNativeOperations(definitionNode.Deserialize<PutConnectorRequest>(ConsoleUpdateExecution.Json)!, nativeOperations);
        ConsoleUpdateExecution.Validate(definition, connector.RowVersion);
        if (connector.CreationPending)
            return await TechnicalConfigurationModelCommand.PrepareAsync(_db, _modelTasks, _audit, connector, ModelOperationVariant,
                null, ConnectorDefinition.From(definition), null, [ExecutionOperationTypes.Create],
                await ModelContextAsync(connector, definition.TechnicalOwnerPersonId, connection.Id, cancellationToken),
                await ToConnectorDtoAsync(connector, cancellationToken), cancellationToken, reason: reason,
                requiredPermissions: required);
        if (nativeOperations.Length > 0)
            await operationService.SaveAsync(connector.PublicId, new(nativeOperations.Select(x => x.ToModel()).ToArray(),
                reason, ReasonRequired: requirements.EffectiveMode == OperationReasonMode.Required), cancellationToken);
        await _audit.WriteCapturedOperationReasonAsync("Create", nameof(Connector), connector.PublicId, null,
            new { connector.Code, connector.Name }, cancellationToken: cancellationToken,
            justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
            module: "Conectores", category: "Configuración", message: "Se creó el Conector.");
        await FormalCatalogNotice.CaptureAsync(_db, connector, [ExecutionOperationTypes.Create], [], cancellationToken,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, connector, cancellationToken), cancellationToken));
        return UseCaseResponse.Ok(await ToConnectorDtoAsync(connector, cancellationToken));
    }

    public object GetCatalog()
    {
        return new
    {
        tipos = new object[]
        {
            CatalogItem("ActiveDirectoryLdap", "Active Directory / LDAP", "LDAP / Directory Services", new[] { "usuarios", "grupos", "estado", "ultimo login" }, new[] { "DC/host", "Base DN", "credencial" }, "Una fila normalizada por usuario y grupo."),
            CatalogItem("SqlServer", "SQL Server", "Microsoft.Data.SqlClient", new[] { "usuarios aplicativos", "roles", "permisos", "estado" }, new[] { "servidor SQL", "base de datos", "tabla", "seguridad integrada o credencial" }, "Una fila normalizada por usuario aplicativo, aplicación y rol."),
            CatalogItem("PowerShell", "PowerShell", "PowerShell gobernado", new[] { "salida estructurada" }, new[] { "host", "plantillas autorizadas", "credencial" }, "Resultado estructurado por operación."),
            CatalogItem("CommandLine", "Línea de comandos", "Proceso gobernado", new[] { "salida estándar estructurada" }, new[] { "ejecutable autorizado", "argumentos", "directorio permitido" }, "Resultado estructurado por operación."),
            CatalogItem("OracleDatabase", "Oracle Database", "ODBC / query configurable", new[] { "usuarios", "roles", "grants" }, new[] { "connection string", "query", "credencial" }, "Una fila normalizada por usuario/rol/grant."),
            CatalogItem("SapRoles", "SAP roles", "RFC de roles ABAP", new[] { "usuarios SAP", "roles PFCG", "vigencias" }, new[] { "destino RFC", "mandante", "cuenta técnica", "SAP .NET Connector" }, "Asignaciones de roles a usuarios existentes; también aplica a SAP sobre HANA."),
            CatalogItem("SapSuccessFactors", "SAP HR / SuccessFactors", "REST/OData", new[] { "legajos", "puestos", "areas", "estado laboral" }, new[] { "endpoint", "autenticacion", "mapeo" }, "Identidades y estructura organizativa."),
            CatalogItem("AS400Adapter", "IBM i / AS400", "ODBC configurable", new[] { "usuarios", "perfiles", "grupos", "permisos" }, new[] { "connection string", "query", "credencial" }, "Una fila por usuario/perfil."),
            CatalogItem("BantotalAdapter", "Bantotal", "DB / API / archivo", new[] { "usuarios", "perfiles", "modulos", "transacciones" }, new[] { "endpoint o base", "query/mapeo", "credencial" }, "Una fila por usuario/perfil/transaccion."),
            CatalogItem("GenericOdbc", "ODBC generico", "System.Data.Odbc", new[] { "cualquier fuente con driver ODBC" }, new[] { "connection string", "query", "credencial" }, "Contrato normalizado configurable."),
            CatalogItem("GenericRestApi", "API REST/OData generica", "HttpClient", new[] { "JSON", "OData value", "data/items" }, new[] { "endpoint", "autenticacion", "array path" }, "Contrato normalizado configurable."),
            CatalogItem("GenericFile", "Archivo CSV / TSV / JSON", "File reader", new[] { "CSV", "TXT", "TSV", "JSON" }, new[] { "ruta de archivo" }, "Contrato normalizado configurable.")
        },
        modos = new object[]
        {
            new { value = "QA", label = "Homologación", description = "Ambiente de homologación con conexión real controlada." },
            new { value = "Production", label = "Producción", description = "Conexión real contra plataforma." }
        },
        camposDisponiblesParaMapeo = new { fields = TargetFields() }
    };
    }

    public async Task<PagedResult<ConnectorRunPublicResponse>> GetRunsAsync(
        Guid id,
        PagedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var connector = await Current<Connector>().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (connector is null)
        {
            return new(Array.Empty<ConnectorRunPublicResponse>(), 0, 1, pageSize);
        }
        var query = Current<ConnectorRun>().Where(x => x.ConnectorId == connector.Id);
        var search = request.Search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = SqlServerTextSearch.WhereContains(query, search, _db.Database.IsSqlServer(), run => run.RunNumber);
        }
        if (request.Filters?.TryGetValue("status", out var rawStatuses) == true)
        {
            var allowedStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ConnectorRunStatuses.Pending,
                ConnectorRunStatuses.Running,
                ConnectorRunStatuses.Completed,
                ConnectorRunStatuses.CompletedWithWarnings,
                ConnectorRunStatuses.Failed,
                ConnectorRunStatuses.Cancelled
            };
            var statuses = rawStatuses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(allowedStatuses.Contains)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (statuses.Length > 0)
            {
                query = query.Where(run => statuses.Contains(run.Status));
            }
        }
        var total = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        System.Linq.Expressions.Expression<Func<ConnectorRun, string>> statusLabel = run =>
            run.Status == ConnectorRunStatuses.Pending ? "Pendiente"
            : run.Status == ConnectorRunStatuses.Running ? "En ejecución"
            : run.Status == ConnectorRunStatuses.Completed ? "Completada"
            : run.Status == ConnectorRunStatuses.CompletedWithWarnings ? "Completada con advertencias"
            : run.Status == ConnectorRunStatuses.Failed ? "Fallida"
            : run.Status == ConnectorRunStatuses.Cancelled ? "Cancelada"
            : run.Status;
        var ordered = request.SortBy?.Trim().ToLowerInvariant() switch
        {
            "runnumber" => descending ? query.OrderBy(x => x.RunNumber == null || x.RunNumber == "").ThenByDescending(x => x.RunNumber).ThenBy(x => x.Id) : query.OrderBy(x => x.RunNumber == null || x.RunNumber == "").ThenBy(x => x.RunNumber).ThenBy(x => x.Id),
            "status" => descending ? query.OrderBy(x => x.Status == null || x.Status == "").ThenByDescending(statusLabel).ThenBy(x => x.Id) : query.OrderBy(x => x.Status == null || x.Status == "").ThenBy(statusLabel).ThenBy(x => x.Id),
            "startedat" => descending ? query.OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.StartedAt).ThenBy(x => x.Id),
            "finishedat" => descending ? query.OrderBy(x => x.FinishedAt == null).ThenByDescending(x => x.FinishedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.FinishedAt == null).ThenBy(x => x.FinishedAt).ThenBy(x => x.Id),
            "recordsread" => descending ? query.OrderByDescending(x => x.RecordsRead).ThenBy(x => x.Id) : query.OrderBy(x => x.RecordsRead).ThenBy(x => x.Id),
            "recordsnormalized" => descending ? query.OrderByDescending(x => x.RecordsNormalized).ThenBy(x => x.Id) : query.OrderBy(x => x.RecordsNormalized).ThenBy(x => x.Id),
            "errorcount" => descending ? query.OrderByDescending(x => x.ErrorCount).ThenBy(x => x.Id) : query.OrderBy(x => x.ErrorCount).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id)
        };
        var items = await ordered.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(run => new ConnectorRunPublicResponse(
                run.PublicId,
                connector.PublicId,
                run.RunNumber,
                run.Status,
                run.TriggeredBy,
                run.DryRun,
                run.StartedAt,
                run.FinishedAt,
                run.RecordsRead,
                run.RecordsNormalized,
                run.ErrorCount,
                run.WarningCount,
                run.Summary,
                _db.ConnectorSyncWarnings.AsNoTracking()
                    .Where(warning => warning.ConnectorRunId == run.Id)
                    .OrderBy(warning => warning.Id)
                    .Select(warning => new ConnectorRunWarningPublicResponse(
                        run.PublicId,
                        warning.Code,
                        warning.Message))
                    .ToArray()))
            .ToListAsync(cancellationToken);
        return new(items, total, page, pageSize);
    }

    public async Task<UseCaseResponse> GetFormatAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await Current<Connector>().FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (connector is null)
        {
            return UseCaseResponse.NotFound();
        }
        var config = await LoadEffectiveConfigurationAsync(connector, cancellationToken);
        var kind = InferConnectorKind(connector, config);
        config = NormalizeConnectorConfigForKind(kind, config);
        var safeConfig = await BuildSanitizedConfigurationAsync(connector, config, cancellationToken);
        return UseCaseResponse.Ok(new { camposDisponiblesParaMapeo = new { fields = TargetFields() }, camposDisponibles = TargetFields(), mapeoConfigurado = ReadArray(config, "fieldMappings"), ejemplo = Array.Empty<object>(), config = safeConfig });
    }

    public async Task<UseCaseResponse> PreviewAsync(
        Guid id,
        JsonElement? payload,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await Current<Connector>().FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (connector is null)
        {
            return UseCaseResponse.NotFound();
        }
        var effectiveConfig = await LoadEffectiveConfigurationAsync(connector, cancellationToken);
        var config = NormalizeConnectorConfigForKind(InferConnectorKind(connector, effectiveConfig), effectiveConfig);
        var mode = NormalizeMode(GetConfigString(config, "mode") ?? "Production");
        var run = new ConnectorRun
        {
            ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
            TechnicalConnectionType = connector.TechnicalConnection.Type,
            ConnectionConfigurationFingerprint = await BuildConnectionFingerprintAsync(connector.TechnicalConnectionId, cancellationToken),
            OperationalConfigurationFingerprint = Fingerprint(connector.OperationalConfigurationJson),
            RunNumber = "RUN-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + connector.Id,
            Status = ConnectorRunStatuses.Running,
            TriggeredBy = "Manual",
            DryRun = true,
            StartedAt = DateTimeOffset.UtcNow,
            Summary = "Validación de conexión iniciada."
        };
        _db.ConnectorRuns.Add(run);
        await ConnectorProcessNotice.StartRunAsync(_db, connector, run, true, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        using var errorContext = _externalErrors?.UseContext(
            new(connector.TechnicalConnection.Type, "Probar conexión y vista previa", connector.Code,
                connector.PublicId, RunId: run.PublicId));
        try
        {
            var limit = payload is { ValueKind: JsonValueKind.Object } body
                && body.TryGetProperty("limit", out var requestedLimit) && requestedLimit.ValueKind == JsonValueKind.Number
                && requestedLimit.TryGetInt32(out var count)
                ? Math.Clamp(count, 1, 50) : 20;
            var preview = await ExecuteConnectorPreviewAsync(connector, config, limit, cancellationToken);
            run.Status = ConnectorRunStatuses.Completed;
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.RecordsRead = preview.Rows.Length;
            run.RecordsNormalized = preview.Rows.Length;
            run.Summary = $"Conexión real validada. {preview.Rows.Length} registros leídos.";
            await _db.SaveChangesAsync(cancellationToken);
            return UseCaseResponse.Ok(new
            {
                success = true,
                recordsRead = preview.Rows.Length,
                errorCount = run.ErrorCount,
                groupCount = preview.AccessCount.HasValue || preview.UserCount.HasValue ? (int?)null : preview.Rows.Count(x => x.TryGetValue("tipo", out var type) && string.Equals(Convert.ToString(type), "Grupo AD", StringComparison.OrdinalIgnoreCase)),
                userCount = preview.UserCount ?? (preview.AccessCount.HasValue ? (int?)null : preview.Rows.Count(x => x.TryGetValue("tipo", out var type) && string.Equals(Convert.ToString(type), "Usuario AD", StringComparison.OrdinalIgnoreCase))),
                accessCount = preview.AccessCount,
                sampleRows = preview.Rows,
                message = preview.Message ?? (preview.AccessCount.HasValue
                    ? preview.UserCount.HasValue
                        ? $"Conexión SQL validada. Muestra: {preview.UserCount} usuarios y {preview.AccessCount} accesos."
                        : $"Conexión SQL validada. Muestra: {preview.AccessCount} accesos. La cantidad de usuarios no está disponible."
                    : preview.Rows.Length > 0 ? $"Conexión validada. {preview.Rows.Length} registros reales leídos." : "Conexión validada sin registros para el filtro configurado."),
                activity = preview.Activity,
                details = new { ambiente = mode, conector = connector.Name, tipo = connector.TechnicalConnection.Type, respuestaPlataforma = new { resultado = "OK", registrosLeidos = preview.Rows.Length, registrosMostrados = preview.Rows.Length }, columnasDevueltas = preview.Rows.SelectMany(x => x.Keys).Distinct().ToArray(), preview.Source }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            run.Status = ConnectorRunStatuses.Cancelled;
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.Summary = "Validación de conexión cancelada; no se guardaron accesos observados.";
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            var diagnostic = _externalErrors is null
                ? ExternalOperationErrorDiagnostics.Build(ex,
                    new(connector.TechnicalConnection.Type, "Probar conexión y vista previa", connector.Code, connector.PublicId, RunId: run.PublicId),
                    run.PublicId.ToString("D"), ExternalOperationErrorRedactor.Secrets(config))
                : await _externalErrors.CaptureAsync(ex,
                new(connector.TechnicalConnection.Type, "Probar conexión y vista previa", connector.Code, connector.PublicId, RunId: run.PublicId),
                ExternalOperationErrorRedactor.Secrets(config));
            var technicalMessage = diagnostic?.Causes.FirstOrDefault()?.Message
                ?? ExternalOperationErrorRedactor.Redact(ex.Message, ExternalOperationErrorRedactor.Secrets(config));
            run.Status = ConnectorRunStatuses.Failed;
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.ErrorCount = 1;
            run.Summary = "No se pudo validar la conexión real: " + technicalMessage;
            _db.ConnectorRunLogs.Add(new ConnectorRunLog
            {
                ConnectorRunId = run.Id, Level = "Error", Message = technicalMessage,
                DetailsJson = JsonSerializer.Serialize(diagnostic, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            });
            await _db.SaveChangesAsync(cancellationToken);
            return new UseCaseResponse(UseCaseHttpStatus.BadRequest, new
            {
                success = false,
                recordsRead = 0,
                errorCount = run.ErrorCount,
                sampleRows = Array.Empty<object>(),
                message = "No se pudo validar la conexión real. " + technicalMessage,
                activity = new[] { "Configuración leída.", "Conexión real fallida.", "No se usaron datos simulados." },
                details = new { ambiente = mode, conector = connector.Name, tipo = connector.TechnicalConnection.Type, error = technicalMessage, diagnostic }
            });
        }
    }

    private IQueryable<T> All<T>() where T : BaseEntity
    {
        return _db.Set<T>().IgnoreQueryFilters();
    }
    private IQueryable<T> Current<T>() where T : BaseEntity
    {
        return _db.Set<T>();
    }
    private sealed record ConnectorPreview(
        Dictionary<string, object?>[] Rows,
        string[] Activity,
        string Source
    )
    {
        public int? UserCount { get; init; }
        public int? AccessCount { get; init; }
        public string? Message { get; init; }
    }

    private async Task<ConnectorPreview> ExecuteConnectorPreviewAsync(
        Connector connector,
        Dictionary<string, object?> config,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var type = InferConnectorKind(connector, config);
        if (type is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
        {
            return await PreviewSqlServerAsync(type, config, cancellationToken);
        }
        if (type.Equals(TechnicalConnectionTypes.ActiveDirectoryLdap, StringComparison.OrdinalIgnoreCase))
        {
            return await Task.Run(() => PreviewActiveDirectory(config), cancellationToken);
        }
        if (SapRoleConnectionConfiguration.AppliesTo(type))
        {
            if (_capture is null)
                throw new InvalidOperationException("No está disponible el servicio de lectura SAP.");
            var preview = await _capture.PreviewAsync(connector.PublicId, limit, cancellationToken);
            if (!preview.Success)
            {
                if (preview.Details.TryGetValue("sapDiagnostic", out var evidence) && evidence is SapFailureDiagnostic sap)
                    throw new SapOperationException(sap);
                throw new InvalidOperationException(preview.Message);
            }
            return new ConnectorPreview(
                preview.SampleRows.Select(row => row.ToDictionary(pair => pair.Key, pair => (object?)pair.Value)).ToArray(),
                preview.Activity.ToArray(), "SAP RFC")
            {
                UserCount = preview.SampleRows.Count,
                Message = preview.Message
            };
        }
        throw new InvalidOperationException("Este tipo de conector todavía no tiene lector productivo implementado. Los lectores disponibles son Active Directory / LDAP, SQL Server y SAP roles.");
    }

    private static string InferConnectorKind(
        Connector connector,
        Dictionary<string, object?> config,
        string? technicalConnectionType = null
    )
    {
        var declared = (technicalConnectionType ?? connector.TechnicalConnection?.Type ?? string.Empty).Trim();
        var nameCode = ((connector.Name ?? string.Empty) + " " + (connector.Code ?? string.Empty)).ToLowerInvariant();

        // El tipo declarado por el conector manda; no se mezclan parámetros AD/SQL.
        // No se infiere SQL por campos heredados de un template anterior, porque eso contaminaba AD con parámetros SQL.
        if (declared.Equals(TechnicalConnectionTypes.SqlServer, StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalConnectionTypes.SqlServer;
        }
        if (declared.Equals(TechnicalConnectionTypes.ActiveDirectoryLdap, StringComparison.OrdinalIgnoreCase) || declared.Contains("ldap", StringComparison.OrdinalIgnoreCase) || declared.Contains("ActiveDirectory", StringComparison.OrdinalIgnoreCase))
        {
            return TechnicalConnectionTypes.ActiveDirectoryLdap;
        }
        if (!string.IsNullOrWhiteSpace(declared))
        {
            return declared;
        }

        var hasSqlShape = !string.IsNullOrWhiteSpace(FirstConfig(config, "sqlServer", "sqlDatabase", "sqlTable", "sqlRoleTable", "sqlConnectionString", "connectionString", "databaseName", "tableName", "roleTableName", "sqlSchema", "sqlRoleColumn", "roleColumn"));
        var legacyHost = FirstConfig(config, "host", "ldapServer");
        var legacyPort = FirstConfig(config, "port");
        var legacyDomain = FirstConfig(config, "domain", "domainNetbios");
        var legacySqlShape = !string.IsNullOrWhiteSpace(legacyHost) && !string.IsNullOrWhiteSpace(legacyPort) && !int.TryParse(legacyPort, out _) &&
                             (string.Equals(legacyDomain, "dbo", StringComparison.OrdinalIgnoreCase) || nameCode.Contains("sql") || legacyHost.Contains("LAPTOP-", StringComparison.OrdinalIgnoreCase) || legacyHost.Contains("\\", StringComparison.OrdinalIgnoreCase) || string.Equals(FirstConfig(config, "userFilter"), "ApplicationUsers", StringComparison.OrdinalIgnoreCase));
        if (hasSqlShape || legacySqlShape || nameCode.Contains("sql"))
        {
            return TechnicalConnectionTypes.SqlServer;
        }
        if (!string.IsNullOrWhiteSpace(FirstConfig(config, "ldapServer", "baseDn", "domainNetbios", "domainDns", "userFilter")))
        {
            return TechnicalConnectionTypes.ActiveDirectoryLdap;
        }
        return TechnicalConnectionTypes.ActiveDirectoryLdap;
    }


    internal static Dictionary<string, object?> NormalizeConnectorConfigForKind(
        string kind,
        Dictionary<string, object?> config
    )
    {
        var normalized = new Dictionary<string, object?>(config, StringComparer.OrdinalIgnoreCase);
        if (kind.Equals(TechnicalConnectionTypes.SqlServer, StringComparison.OrdinalIgnoreCase))
        {
            var legacyHost = FirstConfig(normalized, "host", "ldapServer");
            var legacyDatabase = FirstConfig(normalized, "port");
            var legacySchema = FirstConfig(normalized, "domain", "domainNetbios");
            var legacyTable = FirstConfig(normalized, "userFilter");
            if (!string.IsNullOrWhiteSpace(legacyTable) && legacyTable.Contains("objectClass", StringComparison.OrdinalIgnoreCase))
            {
                legacyTable = null;
            }

            var server = FirstConfig(normalized, "sqlServer", "sqlServerName", "serverName", "server", "dataSource") ?? legacyHost ?? Environment.MachineName;
            var database = FirstConfig(normalized, "sqlDatabase", "sqlDatabaseName", "databaseName", "database", "initialCatalog") ?? (legacyDatabase is not null && !int.TryParse(legacyDatabase, out _) ? legacyDatabase : null) ?? "ApplicationAccess";
            var schema = FirstConfig(normalized, "sqlSchema", "sqlSchemaName", "schema") ?? (string.Equals(legacySchema, "dbo", StringComparison.OrdinalIgnoreCase) ? legacySchema : null) ?? "dbo";
            var table = FirstConfig(normalized, "sqlTable", "sqlTableName", "tableName") ?? legacyTable ?? "ApplicationUsers";
            var roleTable = FirstConfig(normalized, "sqlRoleTable", "roleTableName") ?? "ApplicationUserRoles";
            var integrated = BoolConfig(normalized, true, "sqlIntegratedSecurity", "integratedSecurity", "trustedConnection");
            var encrypt = BoolConfig(normalized, false, "sqlEncrypt", "encrypt");
            var trust = BoolConfig(normalized, true, "sqlTrustServerCertificate", "trustServerCertificate");

            normalized["sqlServer"] = server;
            normalized["sqlServerName"] = server;
            normalized["serverName"] = server;
            normalized["sqlDatabase"] = database;
            normalized["sqlDatabaseName"] = database;
            normalized["databaseName"] = database;
            normalized["sqlSchema"] = schema;
            normalized["sqlTable"] = table;
            normalized["sqlRoleTable"] = roleTable;
            normalized["tableName"] = table;
            normalized["roleTableName"] = roleTable;
            normalized["sqlUserColumn"] = FirstConfig(normalized, "sqlUserColumn", "userColumn") ?? "UserName";
            normalized["userColumn"] = normalized["sqlUserColumn"];
            normalized["sqlRoleColumn"] = NormalizeSqlRoleColumn(FirstConfig(normalized, "sqlRoleColumn", "roleColumn") ?? "RoleCode");
            normalized["roleColumn"] = normalized["sqlRoleColumn"];
            normalized["sqlApplicationColumn"] = FirstConfig(normalized, "sqlApplicationColumn", "applicationColumn") ?? "ApplicationCode";
            normalized["applicationColumn"] = normalized["sqlApplicationColumn"];
            normalized["sqlStatusColumn"] = FirstConfig(normalized, "sqlStatusColumn", "statusColumn") ?? "Status";
            normalized["statusColumn"] = normalized["sqlStatusColumn"];
            normalized["sqlIntegratedSecurity"] = integrated;
            normalized["integratedSecurity"] = integrated;
            normalized["sqlEncrypt"] = encrypt;
            normalized["sqlTrustServerCertificate"] = trust;
            normalized["connectionString"] = $"Server={server};Database={database};Integrated Security={(integrated ? "True" : "False")};Encrypt={(encrypt ? "True" : "False")};TrustServerCertificate={(trust ? "True" : "False")};";
            normalized["accessQuery"] = NormalizeSqlAccessQuery(FirstConfig(normalized, "accessQuery"));
            normalized["readScopes"] = new[] { "cuentas", "accesos", "estadoUso" };

            foreach (var key in new[] { "host", "ldapServer", "port", "domain", "domainNetbios", "domainDns", "baseDn", "userFilter", "useSsl" })
            {
                normalized.Remove(key);
            }
        }
        else if (kind.Equals(TechnicalConnectionTypes.ActiveDirectoryLdap, StringComparison.OrdinalIgnoreCase))
        {
            var configuredDomain = FirstConfig(normalized, "domain");
            var domainDns = FirstConfig(normalized, "domainDns");
            var domainNetbios = FirstConfig(normalized, "domainNetbios");
            if (string.IsNullOrWhiteSpace(domainDns)
                && configuredDomain?.Contains('.') == true)
            {
                domainDns = configuredDomain;
            }
            if (string.IsNullOrWhiteSpace(domainNetbios)
                && configuredDomain?.Contains('.') != true)
            {
                domainNetbios = configuredDomain;
            }
            var authenticationType = FirstConfig(normalized, "ldapAuthentication", "authenticationType", "authType")
                                     ?? ActiveDirectoryLdapConnectionFactory.DefaultAuthenticationType;

            normalized["ldapServer"] = FirstConfig(normalized, "ldapServer", "host") ?? string.Empty;
            normalized["host"] = normalized["ldapServer"];
            normalized["port"] = FirstConfig(normalized, "port") ?? "389";
            normalized["domainDns"] = domainDns ?? string.Empty;
            normalized["domainNetbios"] = domainNetbios ?? string.Empty;
            normalized["domain"] = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
                authenticationType,
                domainDns,
                domainNetbios) ?? configuredDomain ?? string.Empty;
            normalized["ldapAuthentication"] = authenticationType;
            normalized["baseDn"] = FirstConfig(normalized, "baseDn") ?? string.Empty;
            normalized["userFilter"] = ConnectorLdapSearchConfiguration.UserFilter;
            normalized["readScopes"] = new[] { "identidades", "cuentas", "accesos", "estadoUso", "administrativos" };
            foreach (var key in new[] { "sqlServer", "sqlServerName", "serverName", "sqlDatabase", "sqlDatabaseName", "databaseName", "sqlSchema", "sqlTable", "sqlRoleTable", "tableName", "roleTableName", "sqlUserColumn", "sqlRoleColumn", "sqlApplicationColumn", "sqlStatusColumn", "accessQuery", "connectionString", "sqlConnectionString" })
            {
                normalized.Remove(key);
            }
        }
        else if (SapRoleConnectionConfiguration.AppliesTo(kind))
        {
            // El destino pertenece a la Conexión. No inventar mandante ni servidor en el Conector.
            normalized["readScopes"] = new[] { "cuentas", "roles", "vigencias" };
            foreach (var key in new[] { "ldapServer", "baseDn", "domainDns", "domainNetbios", "userFilter", "sqlServer", "sqlServerName", "serverName", "sqlDatabase", "sqlDatabaseName", "databaseName", "sqlSchema", "sqlTable", "sqlRoleTable", "tableName", "roleTableName", "sqlUserColumn", "sqlRoleColumn", "sqlApplicationColumn", "sqlStatusColumn", "sqlConnectionString" })
            {
                normalized.Remove(key);
            }
        }
        else if (kind.Equals(TechnicalConnectionTypes.AS400Adapter, StringComparison.OrdinalIgnoreCase) || kind.Contains("AS400", StringComparison.OrdinalIgnoreCase) || kind.Contains("Ibm", StringComparison.OrdinalIgnoreCase))
        {
            normalized["host"] = FirstConfig(normalized, "host", "system", "server") ?? string.Empty;
            normalized["port"] = FirstConfig(normalized, "port") ?? "446";
            normalized["domain"] = FirstConfig(normalized, "domain", "library") ?? "SATAXIS";
            normalized["library"] = normalized["domain"];
            normalized["connectionString"] = FirstConfig(normalized, "connectionString", "odbcConnectionString", "dsn") ?? $"DSN=AS400_SYSTEM;System={normalized["host"]};";
            normalized["accessQuery"] = FirstConfig(normalized, "accessQuery", "readProgram", "readCommand") ?? "DSPOBJAUT";
            normalized["readScopes"] = new[] { "cuentas", "gruposRoles", "permisos", "administrativos" };
            foreach (var key in new[] { "ldapServer", "baseDn", "domainDns", "domainNetbios", "userFilter", "sqlServer", "sqlServerName", "serverName", "sqlDatabase", "sqlDatabaseName", "databaseName", "sqlSchema", "sqlTable", "sqlRoleTable", "tableName", "roleTableName", "sqlUserColumn", "sqlRoleColumn", "sqlApplicationColumn", "sqlStatusColumn", "sqlConnectionString" })
            {
                normalized.Remove(key);
            }
        }
        normalized["connectorKind"] = kind;
        return normalized;
    }

    private static string NormalizeSqlAccessQuery(
        string? query
    )
    {
        return string.IsNullOrWhiteSpace(query) ? string.Empty : NormalizeLegacySqlRoleQuery(query.Trim());
    }

    private static ConnectorPreview PreviewActiveDirectory(
        Dictionary<string, object?> config
    )
    {
        var host = GetConfigString(config, "ldapServer");
        if (string.IsNullOrWhiteSpace(host))
        {
            host = RequiredConfig(config, "host", "Servidor LDAP");
        }
        var baseDn = RequiredConfig(config, "baseDn", "Base DN");
        var port = int.TryParse(GetConfigString(config, "port"), out var parsedPort) && parsedPort > 0 ? parsedPort : 389;
        var useSsl = bool.TryParse(GetConfigString(config, "useSsl"), out var parsedSsl) && parsedSsl;
        var userFilter = ConnectorLdapSearchConfiguration.UserFilter;
        var username = GetConfigString(config, "username") ?? GetConfigString(config, "bindUser") ?? GetConfigString(config, "credentialUsername");
        var password = GetConfigString(config, "password") ?? GetConfigString(config, "bindPassword") ?? GetConfigString(config, "credentialPassword");
        var authenticationType = GetConfigString(config, "ldapAuthentication")
                                 ?? GetConfigString(config, "authenticationType")
                                 ?? GetConfigString(config, "authType");
        var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
            authenticationType,
            GetConfigString(config, "domainDns"),
            GetConfigString(config, "domainNetbios") ?? GetConfigString(config, "domain"));
        var trustAll = BoolConfig(config, false, "trustAllCertificates");
        var timeout = int.TryParse(GetConfigString(config, "timeoutSeconds"), out var parsedTimeout) ? parsedTimeout : 30;

        using var connection = ActiveDirectoryLdapConnectionFactory.Open(
            host, port, useSsl, trustAll, timeout, authenticationType, username, password, domain);

        // Validación AD sobre las Cuentas y sus accesos observados.
        var groupAttributes = new[] { "sAMAccountName", "cn", "name", "distinguishedName" };
        var userAttributes = new[] { "sAMAccountName", "displayName", "mail", "distinguishedName", "memberOf", "userAccountControl" };
        var userEntries = SearchLdapPreviewEntries(connection, baseDn, userFilter, userAttributes, 10);

        var rows = new List<Dictionary<string, object?>>();
        var usersPreview = new List<object>();

        foreach (var entry in userEntries)
        {
            var dn = FirstAttribute(entry, "distinguishedName") ?? string.Empty;
            var groupDns = AttributeValues(entry, "memberOf").Take(25).ToArray();
            if (groupDns.Length == 0 && !string.IsNullOrWhiteSpace(dn))
            {
                // AD antiguos pueden no devolver memberOf según permisos/filtro. Se busca membresía inversa.
                var escapedDn = EscapeLdapFilterValue(dn);
                var inverse = SearchLdapPreviewEntries(connection, baseDn, $"(&(objectClass=group)(member={escapedDn}))", groupAttributes, 25);
                groupDns = inverse.Select(x => FirstAttribute(x, "distinguishedName") ?? string.Empty).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            }
            var groups = groupDns.Take(10).Select(groupDn => ResolveLdapEntry(connection, groupDn, groupAttributes)).Where(x => x is not null).Cast<SearchResultEntry>().ToArray();
            var groupNames = groups.Select(x => FirstAttribute(x, "sAMAccountName") ?? FirstAttribute(x, "cn") ?? ExtractCn(FirstAttribute(x, "distinguishedName") ?? string.Empty)).Where(x => !string.IsNullOrWhiteSpace(x)).Take(10).ToArray();
            var row = new Dictionary<string, object?>
            {
                ["vista"] = "Usuario con grupos",
                ["tipo"] = "Usuario AD",
                ["usuario"] = FirstAttribute(entry, "sAMAccountName") ?? ExtractCn(dn),
                ["nombre"] = FirstAttribute(entry, "displayName") ?? FirstAttribute(entry, "name"),
                ["correo"] = FirstAttribute(entry, "mail"),
                ["grupos"] = groupDns.Length,
                ["gruposMuestra"] = string.Join("; ", groupNames),
                ["distinguishedName"] = dn,
                ["usoCertificacion"] = "Acceso observado por Cuenta"
            };
            rows.Add(row);
            usersPreview.Add(new
            {
                usuario = row["usuario"],
                nombre = row["nombre"],
                distinguishedName = dn,
                grupos = groupDns.Length,
                gruposMuestra = groupNames
            });
        }

        if (rows.Count == 0)
        {
            rows.Add(new Dictionary<string, object?>
            {
                ["vista"] = "Sin muestra",
                ["tipo"] = "Active Directory",
                ["usuario"] = "Sin usuarios",
                ["distinguishedName"] = baseDn,
                ["usoCertificacion"] = "Revisar base de búsqueda"
            });
        }

        return new ConnectorPreview(
            rows.ToArray(),
            new[]
            {
                "Bind LDAP correcto.",
                $"Usuarios leídos: {userEntries.Count}.",
                "Para cada Cuenta se muestran las membresías que representan sus accesos observados."
            },
            JsonSerializer.Serialize(new
            {
                endpoint = $"LDAP://{host}:{port}/{baseDn}",
                usuariosFiltro = userFilter,
                usuarios = usersPreview
            }));
    }

    private async Task<ConnectorPreview> PreviewSqlServerAsync(
        string type,
        Dictionary<string, object?> config,
        CancellationToken cancellationToken
    )
    {
        config = NormalizeConnectorConfigForKind(type, config);
        var reader = type == TechnicalConnectionTypes.GenericOdbc
            ? new ExternalSqlReadService(true, _externalErrors) : _externalSql;
        var preview = await reader.PreviewAsync(config, cancellationToken);
        var rows = preview.SampleRows
            .Select(row => new Dictionary<string, object?>(row, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        return new ConnectorPreview(
            rows,
            preview.Activity.ToArray(),
            $"{preview.DataSource}/{preview.Database}") { UserCount = preview.UserCount, AccessCount = preview.AccessCount };
    }

    private static string NormalizeSqlRoleColumn(
        string value
    )
    {
        return string.Equals(value, "ApplicationRoleCode", StringComparison.OrdinalIgnoreCase) ? "RoleCode" : value;
    }

    private static string NormalizeLegacySqlRoleQuery(
        string query
    )
    {
        // Algunas versiones anteriores guardaron consultas con la columna ApplicationRoleCode,
        // mientras que el contrato actual usa RoleCode. Se normaliza para conservar compatibilidad.
        return query.Replace("r.ApplicationRoleCode", "r.RoleCode", StringComparison.OrdinalIgnoreCase)
                    .Replace("u.ApplicationRoleCode", "r.RoleCode", StringComparison.OrdinalIgnoreCase)
                    .Replace("ApplicationRoleCode", "RoleCode", StringComparison.OrdinalIgnoreCase);
    }

    private static bool BoolConfig(
        Dictionary<string, object?> config,
        bool fallback,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (!config.TryGetValue(key, out var value) || value is null)
            {
                continue;
            }
            if (value is bool b)
            {
                return b;
            }
            var text = value.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }
            if (bool.TryParse(text, out var parsed))
            {
                return parsed;
            }
            if (text.Equals("1") || text.Equals("yes", StringComparison.OrdinalIgnoreCase) || text.Equals("si", StringComparison.OrdinalIgnoreCase) || text.Equals("sí", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (text.Equals("0") || text.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return fallback;
    }

    private static string? FirstConfig(
        Dictionary<string, object?> config,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            var value = GetConfigString(config, key);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return null;
    }

    private static string SafeIdentifier(
        string value,
        string fallback
    )
    {
        var candidate = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        if (candidate.Length > 128 || candidate.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_')))
        {
            throw new InvalidOperationException($"Identificador SQL inválido: {candidate}");
        }
        return candidate;
    }

    private static string RequiredConfig(
        Dictionary<string, object?> config,
        string key,
        string label
    )
    {
        var value = GetConfigString(config, key);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(label + " es obligatorio.");
        }
        return value.Trim();
    }

    private static string? FirstAttribute(
        SearchResultEntry entry,
        string name
    )
    {
        if (!entry.Attributes.Contains(name) || entry.Attributes[name].Count == 0)
        {
            return null;
        }
        return entry.Attributes[name][0]?.ToString();
    }

    private static IEnumerable<string> AttributeValues(
        SearchResultEntry entry,
        string name
    )
    {
        if (!entry.Attributes.Contains(name))
        {
            yield break;
        }
        foreach (var value in entry.Attributes[name])
        {
            if (value is not null)
        {
            yield return value.ToString() ?? string.Empty;
        }
        }
    }

    private static string ExtractCn(
        string dn
    )
    {
        if (string.IsNullOrWhiteSpace(dn))
        {
            return string.Empty;
        }
        var first = dn.Split(',', 2)[0];
        return first.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) ? first[3..] : first;
    }

    private static List<SearchResultEntry> SearchLdapPreviewEntries(
        LdapConnection connection,
        string baseDn,
        string filter,
        string[] attributes,
        int maxRows
    )
    {
        var entries = new List<SearchResultEntry>();
        var pageSize = Math.Max(1, Math.Min(100, maxRows));
        var cookie = Array.Empty<byte>();
        do
        {
            var request = new SearchRequest(baseDn, filter, SearchScope.Subtree, attributes);
            request.Controls.Add(new PageResultRequestControl(pageSize) { Cookie = cookie });
            var response = (SearchResponse)connection.SendRequest(request);
            foreach (SearchResultEntry entry in response.Entries)
            {
                entries.Add(entry);
                if (entries.Count >= maxRows)
                {
                    return entries;
                }
            }
            var page = response.Controls.OfType<PageResultResponseControl>().FirstOrDefault();
            cookie = page?.Cookie ?? Array.Empty<byte>();
        }
        while (cookie.Length > 0 && entries.Count < maxRows);
        return entries;
    }

    private static SearchResultEntry? ResolveLdapEntry(
        LdapConnection connection,
        string dn,
        string[] attributes
    )
    {
        if (string.IsNullOrWhiteSpace(dn))
        {
            return null;
        }
        try
        {
            var response = (SearchResponse)connection.SendRequest(new SearchRequest(dn, "(objectClass=*)", SearchScope.Base, attributes) { SizeLimit = 1 });
            return response.Entries.Count > 0 ? response.Entries[0] : null;
        }
        catch
        {
            return null;
        }
    }

    private static string EscapeLdapFilterValue(
        string value
    )
    {
        return value
            .Replace("\\", "\\5c", StringComparison.Ordinal)
            .Replace("*", "\\2a", StringComparison.Ordinal)
            .Replace("(", "\\28", StringComparison.Ordinal)
            .Replace(")", "\\29", StringComparison.Ordinal)
            .Replace("\0", "\\00", StringComparison.Ordinal);
    }

    private static object CatalogItem(
        string value,
        string label,
        string tecnologia,
        string[] lee,
        string[] requiere,
        string contrato
    )
    {
        return new
        {
            type = value,
            value,
            label,
            realRoutine = tecnologia,
            tecnologia,
            reads = lee ?? Array.Empty<string>(),
            lee = lee ?? Array.Empty<string>(),
            productionRequired = requiere ?? Array.Empty<string>(),
            requiere = requiere ?? Array.Empty<string>(),
            output = contrato,
            contrato,
            description = contrato
        };
    }

    private static object[] TargetFields()
    {
        return new object[]
    {
        new { field = "employeeNumber", label = "Legajo", required = false, usage = "Relaciona identidad con identidad." },
        new { field = "displayName", label = "Nombre visible", required = false, usage = "Identidad normalizada." },
        new { field = "email", label = "Correo", required = false, usage = "Identidad normalizada." },
        new { field = "username", label = "Nombre de cuenta", required = true, usage = "Cuenta a certificar." },
        new { field = "domain", label = "Dominio", required = false, usage = "Dominio o tenant." },
        new { field = "roleCode", label = "Rol / perfil", required = false, usage = "Rol asignado." },
        new { field = "permissionCode", label = "Permiso", required = true, usage = "Permiso o transaccion." },
        new { field = "groupName", label = "Grupo", required = false, usage = "Grupo de seguridad." },
        new { field = "lastLoginAt", label = "Ultimo ingreso", required = false, usage = "Evidencia de uso." },
        new { field = "status", label = "Estado", required = false, usage = "Activo, bloqueado, baja." }
    };
    }

    private static Dictionary<string, object?> ReadConfig(
        string? json
    )
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            }
            var parsed = JsonSerializer.Deserialize<Dictionary<string, object?>>(json);
            return parsed is null
                ? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object?>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string? GetConfigString(
        Dictionary<string, object?> config,
        string key
    )
    {
        return config.TryGetValue(key, out var value) ? value?.ToString() : null;
    }

    private static object[] ReadArray(
        Dictionary<string, object?> config,
        string key
    )
    {
        if (!config.TryGetValue(key, out var value) || value is null)
        {
            return Array.Empty<object>();
        }
        try
        {
            if (value is JsonElement element)
            {
                if (element.ValueKind == JsonValueKind.Array)
                {
                    return JsonSerializer.Deserialize<object[]>(element.GetRawText()) ?? Array.Empty<object>();
                }
                if (element.ValueKind == JsonValueKind.String)
                {
                    var text = element.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return JsonSerializer.Deserialize<object[]>(text) ?? Array.Empty<object>();
                    }
                }
            }
            if (value is string textValue && !string.IsNullOrWhiteSpace(textValue))
            {
                return JsonSerializer.Deserialize<object[]>(textValue) ?? Array.Empty<object>();
            }
        }
        catch { }
        return Array.Empty<object>();
    }

    private static void ApplyPayload(
        Connector connector,
        JsonElement payload
    )
    {
        connector.Code = (GetString(payload, "code") ?? connector.Code).Trim();
        connector.Name = (GetString(payload, "name") ?? connector.Name).Trim();
        connector.Status = (GetString(payload, "status") ?? connector.Status).Trim();
        connector.Description = GetString(payload, "description") ?? connector.Description;
        connector.ReadOnlyMode = GetBool(payload, "readOnlyMode") ?? connector.ReadOnlyMode;
        connector.SupportsRemediation = !connector.ReadOnlyMode
            && (GetBool(payload, "supportsRemediation") ?? connector.SupportsRemediation);

        var incomingConfig = ReadConfigFromPayload(payload);
        var previousConfig = ReadConfig(connector.OperationalConfigurationJson);
        var mode = NormalizeMode(GetString(payload, "mode")
                                 ?? GetConfigString(incomingConfig, "mode")
                                 ?? GetConfigString(previousConfig, "mode")
                                 ?? "Production");

        var savedConfig = BuildConfiguration(payload, mode, previousConfig);
        foreach (var key in savedConfig.Keys.Where(IsSensitiveConfigurationKey).ToArray())
        {
            savedConfig.Remove(key);
        }
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(savedConfig);
    }

    private static Dictionary<string, object?> BuildConfiguration(
        JsonElement payload,
        string mode,
        Dictionary<string, object?> previousConfig
    )
    {
        var config = new Dictionary<string, object?>(previousConfig, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ReadConfigFromPayload(payload))
        {
            config[kv.Key] = kv.Value;
        }
        foreach (var property in payload.EnumerateObject())
        {
            if (StructuralPayloadKeys.Contains(property.Name))
            {
                continue;
            }
            config[property.Name] = JsonElementToObject(property.Value);
        }
        config["mode"] = mode;
        return config;
    }

    private static Dictionary<string, string> ExtractSensitiveValues(
        Dictionary<string, object?> config
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in config.Keys.Where(IsSensitiveConfigurationKey).ToArray())
        {
            var value = ConfigurationValueToString(config[key]);
            config.Remove(key);
            if (string.IsNullOrWhiteSpace(value)
                || value.Equals(SecretPlaceholder, StringComparison.Ordinal)
                || value.Equals("[REDACTED]", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            result[key] = value;
        }
        return result;
    }

    private static bool IsSensitiveConfigurationKey(
        string key
    )
    {
        return SensitiveConfigurationKeys.Contains(key)
           || key.EndsWith("Password", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Secret", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("Token", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("ApiKey", StringComparison.OrdinalIgnoreCase)
           || key.EndsWith("ConnectionString", StringComparison.OrdinalIgnoreCase);
    }

    private static string ConfigurationValueToString(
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

    private static Dictionary<string, object?> ReadConfigFromPayload(
        JsonElement payload
    )
    {
        if (!payload.TryGetProperty("operationalConfigurationJson", out var value)
            && !payload.TryGetProperty("configurationJson", out value))
        {
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }
        try
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                }
                return JsonSerializer.Deserialize<Dictionary<string, object?>>(text) ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            }
            if (value.ValueKind == JsonValueKind.Object)
            {
                return JsonSerializer.Deserialize<Dictionary<string, object?>>(value.GetRawText()) ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }
        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
    }

    private static object? JsonElementToObject(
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
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            _ => value.GetRawText()
        };
    }

    private async Task<long?> ResolveTechnicalConnectionIdAsync(
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        var value = GetString(payload, "technicalConnectionId");
        if (Guid.TryParse(value, out var publicId))
        {
            var technicalConnectionId = await Current<TechnicalConnection>()
                .Where(x => x.PublicId == publicId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!technicalConnectionId.HasValue)
            {
                return null;
            }
            var deletionPending = await SATAxis.Infrastructure.Persistence.ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                               && x.EntityType == ModelActionExecutionPolicies.TechnicalConnectionEntityType
                               && x.OperationType == ExecutionOperationTypes.Delete
                               && x.EntityId == technicalConnectionId.Value
                               && (x.Status == ExecutionQueueStatuses.Paused
                                   || x.Status == ExecutionQueueStatuses.Scheduled
                                   || x.Status == ExecutionQueueStatuses.Queued
                                   || x.Status == ExecutionQueueStatuses.Retry
                                   || x.Status == ExecutionQueueStatuses.Running), cancellationToken);
            return deletionPending ? null : technicalConnectionId;
        }
        return null;
    }

    internal static string NormalizeMode(
        string value
    )
    {
        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Contains("qa") || normalized.Contains("test") || normalized.Contains("homolog") || normalized.Contains("calidad"))
        {
            return "QA";
        }
        return "Production";
    }

    private static string? GetString(
        JsonElement payload,
        string name
    )
    {
        return payload.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString() : null;
    }

    private static bool? GetBool(
        JsonElement payload,
        string name
    )
    {
        if (!payload.TryGetProperty(name, out var value))
        {
            return null;
        }
        if (value.ValueKind == JsonValueKind.True)
        {
            return true;
        }
        if (value.ValueKind == JsonValueKind.False)
        {
            return false;
        }
        if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed))
        {
            return parsed;
        }
        return null;
    }

    private static string ModeLabel(
        string mode
    )
    {
        return string.Equals(mode, "QA", StringComparison.OrdinalIgnoreCase) ? "Validación/QA" : "Producción";
    }

    private async Task<object> ToConnectorDtoAsync(
        Connector connector,
        CancellationToken cancellationToken,
        IReadOnlyList<GovernedOperationSummaryDto>? governedOperations = null,
        IReadOnlyList<GovernedOperationSummaryDto>? pendingOperations = null
    )
    {
        var technicalConnection = connector.TechnicalConnection;
        if (technicalConnection is null)
        {
            technicalConnection = await Current<TechnicalConnection>()
                .AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == connector.TechnicalConnectionId, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la Conexión Técnica asociada al Conector.");
        }

        var technicalPlatformPublicId = await Current<TechnicalPlatform>()
            .Where(x => x.Id == technicalConnection.TechnicalPlatformId)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);

        var config = ReadConfig(connector.OperationalConfigurationJson);
        var kind = InferConnectorKind(connector, config, technicalConnection.Type);
        var normalizedConfig = NormalizeConnectorConfigForKind(kind, config);
        var editableConfiguration = ToPut(connector, technicalConnection.PublicId, technicalConnection,
            await LoadLegacyLdapBaseDnAsync(technicalConnection, cancellationToken)).Configuration;
        if (kind == TechnicalConnectionTypes.ActiveDirectoryLdap)
            normalizedConfig["baseDn"] = editableConfiguration.BaseDn;
        var safeConfig = await BuildSanitizedConfigurationAsync(connector, normalizedConfig, cancellationToken);
        var mode = NormalizeMode(GetConfigString(normalizedConfig, "mode") ?? "Production");
        var configuredSecretKeys = await Current<TechnicalConnectionParameter>()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId && x.IsSensitive)
            .Select(x => x.Key)
            .ToListAsync(cancellationToken);
        governedOperations ??= (await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ConnectorEntityType,
            new Dictionary<long, Guid> { [connector.Id] = connector.PublicId },
            cancellationToken)).GetValueOrDefault(connector.Id) ?? [];
        pendingOperations ??= (await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(Connector),
            new Dictionary<long, Guid> { [connector.Id] = connector.PublicId },
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [connector.Id] = governedOperations }, cancellationToken))
            .GetValueOrDefault(connector.Id) ?? [];
        var pendingDeletion = governedOperations.FirstOrDefault(operation =>
            operation.OperationType == ExecutionOperationTypes.Delete
            && (operation.BlocksEntityOperations));

        return new
        {
            id = connector.PublicId,
            rowVersion = Convert.ToBase64String(connector.RowVersion),
            technicalConnectionId = technicalConnection.PublicId,
            technicalConnectionCode = technicalConnection.Code,
            technicalOwnerPersonId = connector.TechnicalOwnerPerson?.PublicId,
            technicalOwnerPersonName = connector.TechnicalOwnerPerson is null ? "" : connector.TechnicalOwnerPerson.FirstName + " " + connector.TechnicalOwnerPerson.LastName,
            technicalConnectionName = technicalConnection.Name,
            code = connector.Code,
            recipientRetention = AccountRecipientRetentionPolicy.Resolve(editableConfiguration.RecipientRetentionMode,
                await RecipientRetentionPolicyResolver.ReadDefaultsAsync(_db, cancellationToken)),
            name = connector.Name,
            type = technicalConnection.Type,
            technicalPlatformId = technicalPlatformPublicId?.ToString(),
            status = connector.Status,
            creationPending = connector.CreationPending,
            createdAt = connector.CreatedAt,
            updatedAt = connector.UpdatedAt,
            readOnlyMode = connector.ReadOnlyMode,
            supportsRemediation = connector.SupportsRemediation,
            mode,
            environment = mode,
            environmentLabel = ModeLabel(mode),
            deletionPending = pendingDeletion is not null,
            deletionTaskId = pendingDeletion?.TaskId,
            governedOperations,
            pendingOperations,
            operationalConfigurationJson = JsonSerializer.Serialize(safeConfig),
            applicationIdentifierConfiguration = ApplicationIdentifierConfiguration.FromMechanisms(editableConfiguration.Mechanisms),
            configuration = editableConfiguration,
            configurationJson = JsonSerializer.Serialize(safeConfig),
            secretState = new
            {
                configured = configuredSecretKeys.Count > 0,
                keys = configuredSecretKeys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray()
            },
            description = connector.Description
        };
    }

    private async Task<Dictionary<string, object?>> BuildSanitizedConfigurationAsync(
        Connector connector,
        Dictionary<string, object?> source,
        CancellationToken cancellationToken
    )
    {
        var safe = new Dictionary<string, object?>(source, StringComparer.OrdinalIgnoreCase);
        var configuredKeys = await Current<TechnicalConnectionParameter>()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId && x.IsSensitive)
            .Select(x => x.Key)
            .ToListAsync(cancellationToken);

        foreach (var key in safe.Keys.Where(IsSensitiveConfigurationKey).ToArray())
        {
            safe.Remove(key);
        }
        foreach (var key in configuredKeys)
        {
            safe[key + "Configured"] = true;
        }

        safe["hasStoredCredential"] = configuredKeys.Any(IsCredentialSecretKey);
        safe["hasStoredConnectionString"] = configuredKeys.Any(IsConnectionSecretKey);
        return safe;
    }

    private static bool IsCredentialSecretKey(
        string key
    )
    {
        return key.Contains("password", StringComparison.OrdinalIgnoreCase)
           || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
           || key.Contains("token", StringComparison.OrdinalIgnoreCase)
           || key.Contains("apikey", StringComparison.OrdinalIgnoreCase)
           || key.Contains("authorization", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConnectionSecretKey(
        string key
    )
    {
        return key.Contains("connectionstring", StringComparison.OrdinalIgnoreCase)
           || key.Equals("dsn", StringComparison.OrdinalIgnoreCase)
           || key.Equals("as400Dsn", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string?> LoadLegacyLdapBaseDnAsync(TechnicalConnection connection, CancellationToken cancellationToken)
    {
        if (connection.Type != TechnicalConnectionTypes.ActiveDirectoryLdap) return null;
        var configuration = ReadConfig(connection.ConfigurationJson);
        var parameters = await Current<TechnicalConnectionParameter>()
            .Where(value => value.TechnicalConnectionId == connection.Id
                && (value.Key == "baseDn" || value.Key == "searchBaseDn" || value.Key == "searchBase"))
            .ToListAsync(cancellationToken);
        foreach (var parameter in parameters)
            configuration[parameter.Key] = parameter.IsSensitive ? _secrets.Unprotect(parameter.Value) : parameter.Value;
        return FirstConfig(configuration, "baseDn", "searchBaseDn", "searchBase");
    }

    private async Task<Dictionary<string, object?>> LoadEffectiveConfigurationAsync(
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var config = ReadConfig(connector.TechnicalConnection.ConfigurationJson);
        foreach (var pair in ReadConfig(connector.OperationalConfigurationJson))
        {
            if (OdbcConnectorTransport.IsConnectionProperty(connector.TechnicalConnection.Type, pair.Key)) continue;
            config[pair.Key] = pair.Value;
        }
        var rows = await Current<TechnicalConnectionParameter>()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            var value = row.IsSensitive ? _secrets.Unprotect(row.Value) : row.Value;
            config[row.Key] = ParseStoredConfigurationValue(value, row.ValueType);
        }
        if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            var baseDn = ConnectorLdapSearchConfiguration.ResolveBaseDn(connector, FirstConfig(config, "baseDn", "searchBaseDn", "searchBase"));
            foreach (var key in new[] { "baseDn", "searchBaseDn", "searchBase" }) config.Remove(key);
            config["baseDn"] = baseDn;
            config["userFilter"] = ConnectorLdapSearchConfiguration.UserFilter;
        }
        return config;
    }

    private static object? ParseStoredConfigurationValue(
        string value,
        string? valueType
    )
    {
        if (string.Equals(valueType, "Boolean", StringComparison.OrdinalIgnoreCase)
            && bool.TryParse(value, out var boolean))
        {
            return boolean;
        }
        if (string.Equals(valueType, "Number", StringComparison.OrdinalIgnoreCase)
            && decimal.TryParse(value, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }
        if (string.Equals(valueType, "Json", StringComparison.OrdinalIgnoreCase))
        {
            try { return JsonSerializer.Deserialize<object>(value); }
            catch (JsonException) { return value; }
        }
        return value;
    }

    private async Task<bool> HasConnectorDependenciesAsync(
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        // La Conexión define Plataforma, transporte e identidad física. Una referencia
        // histórica también fija ese destino: cambiarla reinterpretaría evidencia ya
        // persistida aunque la fila dependiente hubiera sido eliminada lógicamente.
        return await _db.AccessGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.AccountDiscoveryExecutions.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.AccountTechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.AutomatedRemediationRuns.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.BusinessApplicationConnectors.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.ConnectorOperationConfigurations.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.ConnectorRuns.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.TechnicalPermissions.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken)
           || await _db.TechnicalRoles.IgnoreQueryFilters().AnyAsync(x => x.ConnectorId == connectorId, cancellationToken);
    }

    private async Task<string> BuildConnectionFingerprintAsync(
        long technicalConnectionId,
        CancellationToken cancellationToken
    )
    {
        var connection = await _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == technicalConnectionId)
            .Select(x => new { x.Type, x.TechnicalPlatformId, x.ConfigurationJson })
            .SingleAsync(cancellationToken);
        var parameters = await _db.TechnicalConnectionParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == technicalConnectionId)
            .OrderBy(x => x.Key)
            .Select(x => new { x.Key, x.Value, x.ValueType, x.IsSensitive })
            .ToListAsync(cancellationToken);
        return Fingerprint(JsonSerializer.Serialize(new { connection, parameters }));
    }

    private static string Fingerprint(
        string? value
    )
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty)));
    }
}
