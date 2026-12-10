using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SqlServerSerialQuery = SATAxis.Infrastructure.Querying.SqlServerSerialQuery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService : IExecutionQueueService
{
    private const int CurrentQueueSettingsSchemaVersion = 1;
    private const string QueueSettingsSchemaVersionKey = "ExecutionQueueSettingsSchemaVersion";
    private const string QueueInitializationCompletedKey = "ExecutionQueue.InitialConfigurationCompleted";
    private const string PersonReconciliationWriterResourceKey = "access-model-person-reconciliation:writer";
    private static readonly string[] DefaultQueues = ExecutionQueueNames.All.ToArray();
    private static readonly string[] UnfinishedQueueStatuses =
    [
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Retry,
        ExecutionQueueStatuses.Paused
    ];
    private static readonly string[] TestDataScenarioJobTypes = TestDataQueueJobTypes.All.ToArray();
    private static readonly string[] ReconciliableAccessRemediationFailureStatuses =
    [
        AccessRemediationStatuses.PendingExecution,
        AccessRemediationStatuses.Running,
        AccessRemediationStatuses.Executed,
        AccessRemediationStatuses.VerificationPending,
        AccessRemediationStatuses.Failed
    ];
    private static readonly JsonSerializerOptions ResourceKeyJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SataxisDbContext _db;
    private readonly ICurrentSysUserService? _currentSysUser;
    private readonly IAuditWriter? _audit;
    private readonly Func<IApplicationConnectorAccountRecipientAccessService>? _recipientAccess;
    private string? _cachedLogLevel;

    public ExecutionQueueService(
        SataxisDbContext db,
        ICurrentSysUserService? currentSysUser = null,
        IAuditWriter? audit = null,
        Func<IApplicationConnectorAccountRecipientAccessService>? recipientAccess = null
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _audit = audit;
        _recipientAccess = recipientAccess;
    }

    public Task<ExecutionQueueItemDto> EnqueueSmokeTestAsync(string queueName,
        CancellationToken cancellationToken = default)
    {
        async Task<ExecutionQueueItemDto> ExecuteAsync(CancellationToken ct)
        {
            var item = await EnqueueAsync(new EnqueueExecutionRequest(
                JobType: ExecutionQueueSystemJobTypes.QueueSmokeTest, QueueName: queueName, PayloadJson: "{}",
                Priority: "Critical", PriorityWeight: 1, RequestSource: "QueueDiagnostics",
                EntityType: "ExecutionQueue", MaxAttempts: 1), ct);
            if (_audit is not null)
                await _audit.WriteAsync("QueueSmokeTestRequested", nameof(ExecutionQueueItem), item.PublicId,
                    newValues: new { queueName }, cancellationToken: ct,
                    module: "Worker", category: "Diagnóstico", message: "Se solicitó una prueba de cola del Worker.");
            return item;
        }
        return _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ExecuteAsync, cancellationToken, IsolationLevel.Serializable)
            : ExecuteAsync(cancellationToken);
    }

    public async Task<ExecutionQueueItemDto> EnqueueAsync(
        EnqueueExecutionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.ExplicitPublicId == Guid.Empty)
            throw new ArgumentException("El identificador del trabajo debe ser válido.");
        if (request.ExplicitPublicId.HasValue && Normalize(request.JobType) != ExecutionQueueTypes.ReportGeneration)
            throw new ArgumentException("El identificador explícito sólo está habilitado para las consultas de reportes.");
        if (Normalize(request.RequestSource) == ReportViewContracts.RequestSource
            && (Normalize(request.JobType) != ExecutionQueueTypes.ReportGeneration || !request.ExplicitPublicId.HasValue
                || ExecutionQueueNames.Normalize(request.QueueName) != ExecutionQueueNames.ReportViews))
            throw new ArgumentException("El origen de vistas de reportes está reservado al registro de consultas del servidor.");
        if (ExecutionQueueNames.Normalize(request.QueueName) == ExecutionQueueNames.ReportViews
            && Normalize(request.RequestSource) != ReportViewContracts.RequestSource
            && Normalize(request.JobType) != ExecutionQueueSystemJobTypes.QueueSmokeTest)
            throw new ArgumentException("La cola de consultas de reportes sólo admite páginas solicitadas por el servidor.");
        if (Normalize(request.JobType) == ExecutionQueueTypes.FormalOrganizationLifecycle
            && request.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole))
            return await EnqueueFormalRelationshipRemovalAsync(request, cancellationToken);
        if (Normalize(request.JobType) == ExecutionQueueTypes.LaborRoleAssignment)
            return await EnqueueAdditionalRoleModelAsync(request, cancellationToken);
        if (Normalize(request.JobType) == ExecutionQueueTypes.LaborRoleRemoval)
            return await EnqueueAdditionalRoleRemovalAsync(request, cancellationToken);
        if (Normalize(request.JobType) is ExecutionQueueTypes.PersonAgileRoleAssignmentApplication or ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval)
            return await EnqueueAgileAssignmentAsync(request, cancellationToken);
        return await EnqueueCoreAsync(request, cancellationToken);
    }

    private async Task<ExecutionQueueItemDto> EnqueueCoreAsync(
        EnqueueExecutionRequest request, CancellationToken cancellationToken)
    {
        request = await PopulateCertificationRunReferenceAsync(request, cancellationToken);
        var jobType = Normalize(request.JobType);
        if (string.IsNullOrWhiteSpace(jobType))
        {
            throw new InvalidOperationException("El tipo de trabajo batch es obligatorio.");
        }

        var settings = await GetSettingsAsync(cancellationToken);
        var requestedQueue = ExecutionQueueNames.Normalize(request.QueueName);
        var queueName = string.IsNullOrWhiteSpace(requestedQueue) || string.Equals(requestedQueue, ExecutionQueueNames.Default, StringComparison.OrdinalIgnoreCase)
            ? ResolveQueueForJobType(jobType)
            : requestedQueue;
        queueName = ExecutionQueueNames.Normalize(queueName);
        if (!ExecutionQueueNames.IsKnown(queueName))
        {
            throw new InvalidOperationException($"La cola batch '{queueName}' no forma parte del catálogo operativo SATAxis.");
        }
        var queueSetting = settings.Queues.FirstOrDefault(x => string.Equals(x.QueueName, queueName, StringComparison.OrdinalIgnoreCase));
        if (queueSetting is null || !queueSetting.Enabled)
        {
            throw new ExecutionQueueDisabledException(queueName);
        }

        var parentCorrelation = request.InternalParentExecutionQueueItemId.HasValue
            ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == request.InternalParentExecutionQueueItemId.Value && !x.IsDeleted)
                .Select(x => x.CorrelationId).SingleOrDefaultAsync(cancellationToken)
            : null;
        if (request.InternalParentExecutionQueueItemId.HasValue && parentCorrelation is null)
            throw new InvalidOperationException("El trabajo de origen no existe o fue eliminado.");

        var item = new ExecutionQueueItem
        {
            PublicId = request.ExplicitPublicId ?? Guid.NewGuid(),
            QueueName = queueName,
            JobType = jobType,
            OperationType = ResolveOperationType(jobType, request.OperationType),
            Status = ExecutionQueueStatuses.Queued,
            Priority = Normalize(request.Priority, "Normal"),
            PriorityWeight = request.PriorityWeight <= 0 ? queueSetting?.PriorityWeight ?? 100 : request.PriorityWeight,
            PayloadJson = NormalizeJson(request.PayloadJson),
            ResourceKeysJson = "[]",
            RequestedBySysUserId = await ResolveCurrentSysUserIdAsync(cancellationToken),
            RequestSource = Normalize(request.RequestSource, "UI"),
            EntityType = request.EntityType ?? string.Empty,
            EntityId = request.InternalEntityId,
            ParentExecutionQueueItemId = request.InternalParentExecutionQueueItemId,
            CorrelationId = string.IsNullOrWhiteSpace(parentCorrelation) ? Guid.NewGuid().ToString("N") : parentCorrelation,
            AvailableAt = request.AvailableAt ?? DateTimeOffset.UtcNow,
            MaxAttempts = Math.Clamp(request.MaxAttempts <= 0 ? queueSetting?.MaxAttempts ?? 3 : request.MaxAttempts, 1, 20),
            ProgressPercent = 0,
            ProgressMessage = BuildQueueFunctionalSummary(jobType, request.PayloadJson)
        };

        if (IsModelChangeJob(jobType) || !string.IsNullOrWhiteSpace(request.OperationType))
        {
            if (!ExecutionOperationTypes.All.Contains(item.OperationType, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("El trabajo de cambio de modelo debe declarar un tipo de operación válido.");
            }
            var (personIds, beforeJson) = ReadModelRegistrationPayload(item.PayloadJson);
            var registeredItem = await ExecutionQueueModelRegistration.RegisterNewAsync(
                _db,
                item,
                personIds,
                (request.Resources ?? Array.Empty<EnqueueExecutionResourceRequest>())
                    .Select(x => new ExecutionQueueResourceDescriptor(x.ResourceKey, x.SafeDescription))
                    .ToArray(),
                beforeJson,
                cancellationToken,
                writeInitialLog: false);
            if (!ReferenceEquals(item, registeredItem))
            {
                if (jobType is ExecutionQueueTypes.LaborRoleAssignment or ExecutionQueueTypes.LaborRoleRemoval
                    && PolicyAccessReconciliationCheckpoint.Read(registeredItem.ResultJson) is null)
                    throw new InvalidOperationException("La solicitud adicional existente no conserva sus destinos y no puede ampliarse.");
                return ToDto(registeredItem);
            }
            item = registeredItem;
            if (jobType is ExecutionQueueTypes.LaborRoleAssignment or ExecutionQueueTypes.LaborRoleRemoval)
                await new AdditionalLaborRoleReconciliationCheckpointService(_db).CaptureAsync(item, cancellationToken);
        }
        else if (request.Resources is { Count: > 0 })
        {
            item = await ExecutionQueueModelRegistration.RegisterResourceConstrainedAsync(
                _db,
                item,
                request.Resources
                    .Select(x => new ExecutionQueueResourceDescriptor(x.ResourceKey, x.SafeDescription))
                    .ToArray(),
                cancellationToken);
        }
        else
        {
            _db.ExecutionQueueItems.Add(item);
            await _db.SaveChangesAsync(cancellationToken);
        }
        var initialDetails = item.RequestSource == ReportViewContracts.RequestSource
            ? "{}" : BuildQueueFunctionalDetails(item.JobType, item.PayloadJson);
        await AddLogAsync(item.Id, "Information", item.ProgressMessage, initialDetails, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(item);
    }

    private static string ResolveOperationType(
        string jobType,
        string? requestedOperationType
    )
    {
        if (!string.IsNullOrWhiteSpace(requestedOperationType))
        {
            return requestedOperationType.Trim();
        }
        return jobType switch
        {
            ExecutionQueueTypes.LaborRoleAssignment => ExecutionOperationTypes.AssignRelation,
            ExecutionQueueTypes.LaborRoleRemoval => ExecutionOperationTypes.RemoveRelation,
            ExecutionQueueTypes.AccessModelReconciliation => ExecutionOperationTypes.Reconcile,
            ExecutionQueueTypes.AccessModelPersonReconciliation => ExecutionOperationTypes.Reconcile,
            ExecutionQueueTypes.GrantPermission => ExecutionOperationTypes.Grant,
            ExecutionQueueTypes.RevokePermission => ExecutionOperationTypes.Revoke,
            _ => string.Empty
        };
    }

    private static (IReadOnlyList<long> PersonIds, string BeforeJson) ReadModelRegistrationPayload(
        string payloadJson
    )
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            var personIds = payload.RootElement.EnumerateObject()
                .FirstOrDefault(x => x.Name.Equals("personIds", StringComparison.OrdinalIgnoreCase)).Value;
            var ids = personIds.ValueKind == JsonValueKind.Array
                ? personIds.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var id) && id > 0)
                    .Select(x => x.GetInt64())
                    .Distinct()
                    .OrderBy(x => x)
                    .ToArray()
                : Array.Empty<long>();
            var before = payload.RootElement.EnumerateObject()
                .FirstOrDefault(x => x.Name.Equals("beforeJson", StringComparison.OrdinalIgnoreCase)).Value;
            var beforeJson = before.ValueKind switch
            {
                JsonValueKind.String => before.GetString() ?? "{}",
                JsonValueKind.Undefined => "{}",
                _ => before.GetRawText()
            };
            return (ids, beforeJson);
        }
        catch (JsonException)
        {
            return (Array.Empty<long>(), "{}");
        }
    }


    private static string BuildQueueFunctionalSummary(
        string jobType,
        string payloadJson
    )
    {
        var values = TryReadPayload(payloadJson);
        string Get(
            params string[] keys
        )
        {
            foreach (var key in keys)
            {
                if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
            return string.Empty;
        }
        var action = Get("action", "operation", "accion", "Operation");
        var person = Get("personName", "persona", "person", "displayName", "PersonName");
        var account = Get("accountName", "account", "username", "cuenta", "Username");
        var role = Get("roleName", "role", "rol", "laborRoleName", "RoleName");
        var permission = Get("permissionName", "permission", "permiso", "PermissionName");
        var connector = Get("connectorName", "connector", "conector", "ConnectorName");
        var platform = Get("platform", "platformType", "plataforma", "Platform");
        var validUntil = Get("validUntil", "expiresAt", "vigenteHasta", "ValidUntil");
        var bits = new List<string>();
        if (!string.IsNullOrWhiteSpace(action))
        {
            bits.Add(action);
        }
        else bits.Add(TranslateJob(jobType));
        if (!string.IsNullOrWhiteSpace(role))
        {
            bits.Add("rol '" + role + "'");
        }
        if (!string.IsNullOrWhiteSpace(permission))
        {
            bits.Add("permiso '" + permission + "'");
        }
        if (!string.IsNullOrWhiteSpace(account))
        {
            bits.Add("cuenta " + account);
        }
        if (!string.IsNullOrWhiteSpace(person))
        {
            bits.Add("identidad " + person);
        }
        if (!string.IsNullOrWhiteSpace(platform) || !string.IsNullOrWhiteSpace(connector))
        {
            bits.Add("plataforma " + string.Join(" / ", new [] { platform, connector }.Where(x => !string.IsNullOrWhiteSpace(x))));
        }
        if (!string.IsNullOrWhiteSpace(validUntil))
        {
            bits.Add("vence " + validUntil);
        }
        return string.Join(" · ", bits);
    }

    private static string BuildQueueFunctionalDetails(
        string jobType,
        string payloadJson
    )
    {
        var values = TryReadPayload(payloadJson);
        if (values.Count == 0)
        {
            return payloadJson;
        }
        var publicKeys = new[] { "action", "operation", "personName", "persona", "accountName", "username", "roleName", "permissionName", "connectorName", "platform", "validFrom", "validUntil", "reason", "motivo" };
        var useful = values
            .Where(x => publicKeys.Any(k => string.Equals(k, x.Key, StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(x => x.Key, x => x.Value);
        return JsonSerializer.Serialize(new
        {
            resumen = BuildQueueFunctionalSummary(jobType, payloadJson),
            datos = useful,
            tecnico = new { tipoTrabajo = jobType, parametros = values }
        });
    }

    private static Dictionary<string, string> TryReadPayload(
        string payloadJson
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return result;
        }
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => prop.Value.ToString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText()
                };
            }
        }
        catch { }
        return result;
    }

    private static string TranslateJob(
        string jobType
    )
    {
        return jobType switch
        {
            "LaborRoleAssignment" => "Asignar rol laboral",
            "LaborRoleRemoval" => "Revocar rol laboral",
            "GrantPermission" => "Asignar permiso",
            "RevokePermission" => "Revocar permiso",
            ExecutionQueueTypes.AccessRemediationExecution => "Ejecutar cambio de acceso",
            ExecutionQueueTypes.AccessModelPersonReconciliation => "Reconciliar acceso individual",
            "CertificationCampaign" => "Ejecutar certificación",
            "ReportGeneration" => "Generar reporte",
            TestDataQueueJobTypes.Load => "Cargar datos de prueba",
            TestDataQueueJobTypes.Activate => "Activar datos de prueba",
            TestDataQueueJobTypes.Deactivate => "Desactivar datos de prueba",
            TestDataQueueJobTypes.Remove => "Retirar datos de prueba",
            CertificationCampaignQueueJobTypes.Execute => "Ejecutar campaña de certificación",
            CertificationCampaignQueueJobTypes.RetryFailedSources => "Reintentar fuentes fallidas de certificación",
            CertificationCampaignQueueJobTypes.RemediateRun => "Generar remediaciones de certificación",
            _ => string.IsNullOrWhiteSpace(jobType) ? "Trabajo batch" : HumanizeJobType(jobType)
        };
    }

    private static string HumanizeJobType(
        string jobType
    )
    {
        var normalized = jobType.Replace('-', ' ').Replace('.', ' ').Replace('_', ' ');
        return string.Join(' ', normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(token => char.ToUpperInvariant(token[0]) + token[1..]));
    }

    public async Task<PagedResult<ExecutionQueueItemDto>> ListAsync(
        PagedRequest request,
        string? status = null,
        string? queueName = null,
        string? jobType = null,
        CancellationToken cancellationToken = default,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null
    )
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 300);
        var query = AvailableProductQueries.Queue(_db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), _db);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var statuses = status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = statuses.Length > 1 ? query.Where(x => statuses.Contains(x.Status)) : query.Where(x => x.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(queueName))
        {
            query = query.Where(x => x.QueueName == queueName);
        }
        if (!string.IsNullOrWhiteSpace(jobType))
        {
            query = query.Where(x => x.JobType == jobType);
        }
        if (from.HasValue)
        {
            query = query.Where(x => x.CreatedAt >= from.Value);
        }
        if (to.HasValue)
        {
            query = query.Where(x => x.CreatedAt <= to.Value);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            if (Guid.TryParse(term, out var publicId))
            {
                var queueItems = _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters();
                query = query.Where(x => x.PublicId == publicId
                    || queueItems.Any(blocker => !blocker.IsDeleted
                        && blocker.PublicId == publicId
                        && (x.WaitingForExecutionQueueItemId == blocker.Id
                            || x.PredecessorExecutionQueueItemId == blocker.Id
                            || x.ParentExecutionQueueItemId == blocker.Id))
                    || x.JobType.Contains(term) || x.QueueName.Contains(term) || x.CorrelationId.Contains(term)
                    || x.EntityType.Contains(term) || x.ProgressMessage.Contains(term) || x.ErrorMessage.Contains(term));
            }
            else
            {
                query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                    x => x.JobType, x => x.QueueName, x => x.CorrelationId, x => x.EntityType,
                    x => x.ProgressMessage, x => x.ErrorMessage);
            }
        }

        var total = await query.CountAsync(cancellationToken);
        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = request.SortBy?.ToLowerInvariant() switch
        {
            "publicid" => descending
                ? query.OrderByDescending(x => x.PublicId.ToString()).ThenBy(x => x.Id)
                : query.OrderBy(x => x.PublicId.ToString()).ThenBy(x => x.Id),
            "queuename" => OrderByQueueLabel(query, descending),
            "jobtype" => ExecutionQueueJobTypeOrdering.Apply(query, descending),
            "status" => OrderByQueueStatusLabel(query, descending),
            "progresspercent" => descending
                ? query.OrderByDescending(x => x.ProgressPercent < 0 ? 0 : x.ProgressPercent > 100 ? 100 : x.ProgressPercent).ThenBy(x => x.Id)
                : query.OrderBy(x => x.ProgressPercent < 0 ? 0 : x.ProgressPercent > 100 ? 100 : x.ProgressPercent).ThenBy(x => x.Id),
            "attempts" => descending
                ? query.OrderByDescending(x => x.Attempts).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Attempts).ThenBy(x => x.Id),
            "startedat" => descending
                ? query.OrderBy(x => x.StartedAt == null).ThenByDescending(x => x.StartedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.StartedAt == null).ThenBy(x => x.StartedAt).ThenBy(x => x.Id),
            "finishedat" => descending
                ? query.OrderBy(x => x.FinishedAt == null).ThenByDescending(x => x.FinishedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.FinishedAt == null).ThenBy(x => x.FinishedAt).ThenBy(x => x.Id),
            "lockedbyworkername" => descending
                ? query.OrderBy(x => x.LockedByWorkerName == "").ThenByDescending(x => x.LockedByWorkerName).ThenBy(x => x.Id)
                : query.OrderBy(x => x.LockedByWorkerName == "").ThenBy(x => x.LockedByWorkerName).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Id)
        };
        // Los cambios gobernados necesitan sus acciones persistidas para conservar la misma
        // etiqueta que el detalle. El payload se usa en la proyección y no se publica.
        var governedJobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
        var rows = await ordered.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new ExecutionQueueItem
            {
                Id = x.Id,
                PublicId = x.PublicId,
                RowVersion = x.RowVersion,
                QueueName = x.QueueName,
                JobType = x.JobType,
                OperationType = x.OperationType,
                OperationVersion = x.OperationVersion,
                Status = x.Status,
                Priority = x.Priority,
                PriorityWeight = x.PriorityWeight,
                PayloadJson = x.RequestSource == ReportViewContracts.RequestSource ? "{}" : ((x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission
                    || x.JobType == ExecutionQueueTypes.RevokePermission)
                    && (x.EntityId == null || x.EntityId <= 0
                        || x.EntityType != nameof(AccessRemediationTask))
                    || governedJobTypes.Contains(x.JobType)
                    || x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                    || x.Status != ExecutionQueueStatuses.Completed && x.ResultJson.Contains(ExecutionQueueCompletionCheckpoint.ResultProperty)
                    || x.Status == ExecutionQueueStatuses.Failed && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                        || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission)
                    ? x.PayloadJson : "{}"),
                RequestSource = x.RequestSource,
                EntityType = x.EntityType,
                EntityId = x.EntityId,
                EntitySequence = x.EntitySequence,
                PredecessorExecutionQueueItemId = x.PredecessorExecutionQueueItemId,
                ParentExecutionQueueItemId = x.ParentExecutionQueueItemId,
                CorrelationId = x.CorrelationId,
                AvailableAt = x.AvailableAt,
                StartedAt = x.StartedAt,
                FinishedAt = x.FinishedAt,
                LockedUntil = x.LockedUntil,
                LockedByWorkerName = x.LockedByWorkerName,
                Attempts = x.Attempts,
                MaxAttempts = Math.Max(x.MaxAttempts, x.Attempts),
                LastHeartbeatAt = x.LastHeartbeatAt,
                ProgressPercent = x.ProgressPercent,
                ProgressCurrent = x.ProgressCurrent,
                ProgressTotal = x.ProgressTotal,
                ProgressMessage = x.ProgressMessage,
                WaitingForExecutionQueueItemId = x.WaitingForExecutionQueueItemId,
                WaitingForResource = x.WaitingForResource,
                WaitingReasonCode = x.WaitingReasonCode,
                LastProgressAt = x.LastProgressAt,
                PauseRequested = x.PauseRequested,
                PausedAt = x.PausedAt,
                PauseReason = x.PauseReason,
                CancelRequested = x.CancelRequested,
                CancelRequestedAt = x.CancelRequestedAt,
                CancelReason = x.CancelReason,
                ResultJson = x.RequestSource == ReportViewContracts.RequestSource ? "{}" : (x.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode
                    || x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission
                    || x.JobType == ExecutionQueueTypes.RevokePermission
                    || x.Status != ExecutionQueueStatuses.Completed && x.ResultJson.Contains(ExecutionQueueCompletionCheckpoint.ResultProperty)
                    ? x.ResultJson : "{}"),
                ErrorMessage = x.ErrorMessage
            }).ToListAsync(cancellationToken);
        var items = await ToOperationalDtosAsync(rows, cancellationToken);
        return new PagedResult<ExecutionQueueItemDto>(items.Select(item => item with
        {
            PayloadJson = ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson) ? item.PayloadJson : "{}",
            ListResultJson = ListOperationResultJson(item)
        }).ToArray(), total, page, pageSize);
    }

    private static string ListOperationResultJson(ExecutionQueueItemDto item)
    {
        if (item.JobType is not (ExecutionQueueTypes.AccessRemediationExecution
            or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
            || string.IsNullOrWhiteSpace(item.ResultJson)) return "{}";
        try
        {
            using var document = JsonDocument.Parse(item.ResultJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return "{}";
            var result = document.RootElement;
            var status = result.TryGetProperty("status", out var lowerStatus) ? lowerStatus
                : result.TryGetProperty("Status", out var upperStatus) ? upperStatus : default;
            if (status.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(status.GetString())) return "{}";
            var error = result.TryGetProperty("errorMessage", out var lowerError) ? lowerError
                : result.TryGetProperty("ErrorMessage", out var upperError) ? upperError : default;
            return JsonSerializer.Serialize(new
            {
                status = status.GetString(),
                errorMessage = error.ValueKind == JsonValueKind.String ? error.GetString() : string.Empty
            });
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    public async Task<ExecutionQueueItemDto?> GetByInternalIdAsync(
        long id,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        return item is null ? null : (await ToOperationalDtosAsync([item], cancellationToken))[0];
    }

    private static IOrderedQueryable<ExecutionQueueItem> OrderByQueueLabel(IQueryable<ExecutionQueueItem> query, bool descending)
    {
        System.Linq.Expressions.Expression<Func<ExecutionQueueItem, string>> label = item =>
            item.QueueName == "certification" ? "Certificaciones" :
            item.QueueName == "iam-access" ? "Asignación de accesos" :
            item.QueueName == "imports" ? "Importaciones" :
            item.QueueName == "platform-remediation" ? "Remediaciones" :
            item.QueueName == "reports" ? "Reportes" :
            item.QueueName == "notifications" ? "Notificaciones" :
            item.QueueName == "scheduled" ? "Procesos programados" :
            item.QueueName == "default" ? "General" : item.QueueName;
        var presentFirst = query.OrderBy(item => item.QueueName == null || item.QueueName == "");
        return (descending ? presentFirst.ThenByDescending(label) : presentFirst.ThenBy(label)).ThenBy(item => item.Id);
    }

    private static IOrderedQueryable<ExecutionQueueItem> OrderByQueueStatusLabel(IQueryable<ExecutionQueueItem> query, bool descending)
    {
        var selector = OperationalStatusLabel<ExecutionQueueItem>();
        var presentFirst = query.OrderBy(item => item.Status == null || item.Status == "");
        return (descending ? presentFirst.ThenByDescending(selector) : presentFirst.ThenBy(selector)).ThenBy(item => item.Id);
    }

    private static System.Linq.Expressions.Expression<Func<TEntity, string>> OperationalStatusLabel<TEntity>()
    {
        var labels = new Dictionary<string, string>
        {
            ["Queued"] = "En cola", ["Scheduled"] = "Programado", ["Running"] = "Ejecutando",
            ["Paused"] = "Pausado", ["Retry"] = "Reintento", ["Completed"] = "Finalizado",
            ["Failed"] = "Error", ["Cancelled"] = "Cancelado", ["Rejected"] = "Rechazado",
            ["Created"] = "Solicitado", ["PendingApproval"] = "Pendiente de aprobación", ["Approved"] = "Aprobado",
            ["PendingExecution"] = "Pendiente de ejecución", ["PendingResolution"] = "Pendiente de resolver identidad",
            ["PendingObservation"] = "Pendiente de consultar el acceso externo", ["VerificationPending"] = "Pendiente de verificación",
            ["Verified"] = "Verificado", ["Executed"] = "Ejecutado", ["Closed"] = "Cerrado", ["Deleted"] = "Eliminado",
            ["Requested"] = "Solicitado", ["Acknowledged"] = "Confirmado", ["Pending"] = "Pendiente",
            ["Online"] = "En línea", ["Offline"] = "Fuera de línea", ["Idle"] = "Disponible"
        };
        var parameter = System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "item");
        var status = System.Linq.Expressions.Expression.Property(parameter, nameof(ExecutionQueueItem.Status));
        System.Linq.Expressions.Expression label = System.Linq.Expressions.Expression.Call(
            typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!,
            System.Linq.Expressions.Expression.Constant("Estado no reconocido ("), status, System.Linq.Expressions.Expression.Constant(")"));
        foreach (var pair in labels)
            label = System.Linq.Expressions.Expression.Condition(
                System.Linq.Expressions.Expression.Equal(status, System.Linq.Expressions.Expression.Constant(pair.Key)),
                System.Linq.Expressions.Expression.Constant(pair.Value), label);
        return System.Linq.Expressions.Expression.Lambda<Func<TEntity, string>>(label, parameter);
    }

    private sealed record ObservationRecipientSnapshot(
        long Id,
        bool IsDeleted,
        long PersonId,
        long AccountTechnicalConnectionId,
        string Status);

    private sealed record ObservationIdentitySnapshot(
        long Id,
        bool IsDeleted,
        long AccountId,
        long ConnectorId,
        string ResolutionStatus,
        string? ExternalAccountId);

    private static string? ResolveObservationBlockReason(
        AccessRemediationTask? task,
        IReadOnlyDictionary<long, ObservationRecipientSnapshot> recipients,
        IReadOnlyDictionary<long, ObservationIdentitySnapshot> identities)
    {
        if (task is null)
            return "No se pudo resolver la tarea de acceso relacionada.";
        if (task.Status != AccessRemediationStatuses.Failed || task.IsDryRunOnly
            || !task.AccountId.HasValue || !task.BusinessApplicationId.HasValue || !task.ConnectorId.HasValue
            || task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue)
            return "La tarea relacionada no cumple las condiciones para consultar sin modificar.";

        long? identityId = task.AccountTechnicalConnectionId;
        if (task.ApplicationConnectorAccountRecipientId.HasValue)
        {
            if (!recipients.TryGetValue(task.ApplicationConnectorAccountRecipientId.Value, out var recipient)
                || recipient.IsDeleted
                || recipient.PersonId != task.PersonId
                || recipient.Status is not ("" or "Active" or "Activo" or "Approved" or "Aprobado"))
                return "La Cuenta receptora ya no está activa o no coincide con la Identidad de la tarea.";
            identityId = recipient.AccountTechnicalConnectionId;
        }

        if (!identityId.HasValue || !identities.TryGetValue(identityId.Value, out var identity)
            || identity.IsDeleted || identity.AccountId != task.AccountId || identity.ConnectorId != task.ConnectorId
            || (task.AccountTechnicalConnectionId.HasValue && identity.Id != task.AccountTechnicalConnectionId.Value))
            return "La Cuenta y el Conector actuales no coinciden con el objetivo de la operación fallida.";

        if (identity.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || string.IsNullOrWhiteSpace(identity.ExternalAccountId))
            return "La identidad externa debe estar verificada antes de consultar. Esta acción no crea ni vincula Cuentas.";

        return null;
    }

    public Task<PolicyAccessReconciliationCheckpoint> ConfirmContextualModelPopulationByInternalIdAsync(
        long internalId, string workerName, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db,
            ct => new ContextualModelPopulationReconciliationCheckpointService(_db).ConfirmAsync(internalId, workerName, ct),
            cancellationToken, IsolationLevel.Serializable);

    private async Task<List<ExecutionQueueItemDto>> ToOperationalDtosAsync(
        IReadOnlyList<ExecutionQueueItem> items, CancellationToken cancellationToken)
    {
        var modelResults = await ModelReconciliationCheckpointReader.ReadResultsAsync(_db, items, cancellationToken);
        var relatedQueueItemIds = items
            .SelectMany(x => new[] { x.WaitingForExecutionQueueItemId, x.PredecessorExecutionQueueItemId })
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToArray();
        var relatedQueuePublicIds = relatedQueueItemIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(x => relatedQueueItemIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var waitingResourceReferences = await ExecutionQueueWaitingResourceReferenceResolver.ResolveAsync(
            _db,
            items,
            cancellationToken);
        var blockingChains = await ResolveBlockingChainsAsync(items, cancellationToken);
        var parentItemIds = items.Select(x => x.Id).Distinct().ToArray();
        var directDependencyRows = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && UnfinishedQueueStatuses.Contains(x.Status)
                        && ((x.WaitingForExecutionQueueItemId.HasValue
                             && parentItemIds.Contains(x.WaitingForExecutionQueueItemId.Value))
                            || (x.PredecessorExecutionQueueItemId.HasValue
                                && parentItemIds.Contains(x.PredecessorExecutionQueueItemId.Value))
                            || (x.ParentExecutionQueueItemId.HasValue
                                && parentItemIds.Contains(x.ParentExecutionQueueItemId.Value))))
            .Select(x => new
            {
                DependentId = x.Id,
                x.WaitingForExecutionQueueItemId,
                x.PredecessorExecutionQueueItemId,
                x.ParentExecutionQueueItemId
            })
            .ToListAsync(cancellationToken);
        var directDependentCounts = directDependencyRows
            .SelectMany(row => new (long DependentId, long? BlockerId)[]
            {
                (row.DependentId, row.WaitingForExecutionQueueItemId),
                (row.DependentId, row.PredecessorExecutionQueueItemId),
                (row.DependentId, row.ParentExecutionQueueItemId)
            })
            .Where(reference => reference.BlockerId.HasValue
                                && reference.DependentId != reference.BlockerId.Value
                                && parentItemIds.Contains(reference.BlockerId.Value))
            .Select(reference => (reference.DependentId, BlockerId: reference.BlockerId!.Value))
            .Distinct()
            .GroupBy(reference => reference.BlockerId)
            .ToDictionary(group => group.Key, group => group.Count());
        var descendantsByParent = await ExecutionQueueDescendantQuery.LoadAsync(
            _db,
            parentItemIds,
            cancellationToken);
        var childSummaries = await ExecutionQueueDescendantQuery.SummariesAsync(_db, descendantsByParent, cancellationToken);
        var result = items.Select(item =>
        {
            var dto = ToDto(item);
            waitingResourceReferences.TryGetValue(item.Id, out var resourceReference);
            dto = dto with
            {
                DirectDependentCount = directDependentCounts.GetValueOrDefault(item.Id),
                WaitingForResource = ExecutionQueueWaitingResourceReferenceResolver.PublicDescription(
                    item.WaitingForResource,
                    resourceReference),
                ProgressMessage = ExecutionQueueWaitingResourceReferenceResolver.PublicProgressMessage(
                    item.ProgressMessage,
                    item.WaitingForResource,
                    resourceReference)
            };
            if (item.WaitingForExecutionQueueItemId.HasValue
                && relatedQueuePublicIds.TryGetValue(item.WaitingForExecutionQueueItemId.Value, out var publicId))
            {
                dto = dto with { WaitingForExecutionQueueItemPublicId = publicId };
            }
            if (item.PredecessorExecutionQueueItemId.HasValue
                && relatedQueuePublicIds.TryGetValue(item.PredecessorExecutionQueueItemId.Value, out var predecessorPublicId))
            {
                dto = dto with { PredecessorExecutionQueueItemPublicId = predecessorPublicId };
            }
            if (resourceReference is not null)
            {
                dto = dto with { WaitingResourceReference = resourceReference };
            }
            if (blockingChains.TryGetValue(item.Id, out var blockingChain))
            {
                dto = dto with
                {
                    BlockingChain = blockingChain.Items,
                    BlockingChainWarning = blockingChain.Warning
                };
            }
            if (childSummaries.TryGetValue(item.Id, out var childSummary))
            {
                dto = dto with { ChildSummary = childSummary };
            }
            if (modelResults.TryGetValue(item.Id, out var modelResult))
                dto = dto with { ResultJson = modelResult };
            return dto;
        }).ToList();
        var candidates = items.Where(x => ExecutionQueueOperationLabels.UsesAccessTask(x.JobType))
            .ToDictionary(x => x.Id, ResolveAccessRemediationTaskId);
        if (candidates.Count == 0) return await WithActionCapabilitiesAsync(items, result, cancellationToken);
        var taskIds = candidates.Values.Where(x => x > 0).Distinct().ToArray();
        var tasks = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && taskIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var frozenConnectorIds = tasks.Values.Where(x => FrozenIdempotentReplayEvidence.HasLegacyMutation(x.ResultSummary))
            .Select(x => x.ConnectorId).Distinct().ToArray();
        var frozenConnectionTypes = frozenConnectorIds.Length == 0 ? new Dictionary<long, string>()
            : await _db.Connectors.AsNoTracking().Where(x => frozenConnectorIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.TechnicalConnection.Type, cancellationToken);
        var frozenRetryEvidence = new Dictionary<long, FrozenIdempotentReplayEvidence>();
        var observationTaskIds = items.Where(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution && x.Status == ExecutionQueueStatuses.Failed)
            .Select(ResolveAccessRemediationTaskId).ToHashSet();
        var observationTargets = await AccessRemediationObservationTarget.ValidateAsync(_db,
            tasks.Values.Where(x => observationTaskIds.Contains(x.Id)).ToArray(), cancellationToken);
        var recipientIds = tasks.Values
            .Where(task => task.ApplicationConnectorAccountRecipientId.HasValue)
            .Select(task => task.ApplicationConnectorAccountRecipientId!.Value)
            .Distinct()
            .ToArray();
        var recipients = recipientIds.Length == 0
            ? new Dictionary<long, ObservationRecipientSnapshot>()
            : await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(recipient => recipientIds.Contains(recipient.Id))
                .Select(recipient => new ObservationRecipientSnapshot(
                    recipient.Id,
                    recipient.IsDeleted,
                    recipient.PersonId,
                    recipient.AccountTechnicalConnectionId,
                    recipient.Status))
                .ToDictionaryAsync(recipient => recipient.Id, cancellationToken);
        var identityIds = tasks.Values
            .Where(task => task.AccountTechnicalConnectionId.HasValue)
            .Select(task => task.AccountTechnicalConnectionId!.Value)
            .Concat(recipients.Values.Select(recipient => recipient.AccountTechnicalConnectionId))
            .Distinct()
            .ToArray();
        var identities = identityIds.Length == 0
            ? new Dictionary<long, ObservationIdentitySnapshot>()
            : await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(identity => identityIds.Contains(identity.Id))
                .Select(identity => new ObservationIdentitySnapshot(
                    identity.Id,
                    identity.IsDeleted,
                    identity.AccountId,
                    identity.ConnectorId,
                    identity.ResolutionStatus,
                    identity.ExternalAccountId))
                .ToDictionaryAsync(identity => identity.Id, cancellationToken);
        // Consultas agrupadas por página: tarea, destinatario, identidad y resumen; nunca una por fila.
        var executions = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityId.HasValue && taskIds.Contains(x.EntityId.Value)
                && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission
                    || x.JobType == ExecutionQueueTypes.AccessRemediationObservation))
            .GroupBy(x => x.EntityId!.Value)
            .Select(g => new
            {
                TaskId = g.Key,
                NewestId = g.Max(x => x.JobType == ExecutionQueueTypes.AccessRemediationObservation ? 0 : x.Id),
                ActiveCount = g.Count(x => x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Paused)
            }).ToDictionaryAsync(x => x.TaskId, cancellationToken);
        var resumeBlocks = new Dictionary<long, string?>();
        var busyAccessJobs = new HashSet<long>();
        var completionTaskIds = items.Where(item => tasks.TryGetValue(item.EntityId ?? 0, out var task)
                && IsVerifiedCompletionCandidate(item, task)).Select(item => item.EntityId!.Value).Distinct().ToArray();
        var completedRuns = completionTaskIds.Length == 0 ? new Dictionary<long, AutomatedRemediationRun>()
            : await _db.AutomatedRemediationRuns.AsNoTracking().Where(run => completionTaskIds.Contains(run.AccessRemediationTaskId)
                    && !run.IsDryRun && run.Status == AccessRemediationStatuses.Verified)
                .GroupBy(run => run.AccessRemediationTaskId).Select(group => group.OrderByDescending(run => run.Id).First())
                .ToDictionaryAsync(run => run.AccessRemediationTaskId, cancellationToken);
        for (var index = 0; index < result.Count; index++)
        {
            var dto = result[index];
            if (!candidates.TryGetValue(dto.Id, out var taskId)) continue;
            tasks.TryGetValue(taskId, out var relatedTask);
            var completion = ReadCompletion(items[index]) ?? VerifiedCompletion(items[index], relatedTask, completedRuns.GetValueOrDefault(taskId));
            if (completion is not null)
                dto = dto with { ResultJson = ExecutionQueueCompletionCheckpoint.Create(dto.PublicId, dto.JobType,
                    dto.EntityType, dto.EntityId, dto.PayloadJson, completion).Write(dto.ResultJson) };
            var frozen = relatedTask is null ? null : FrozenIdempotentReplayEvidence.Create(items[index], relatedTask,
                frozenConnectionTypes.GetValueOrDefault(relatedTask.ConnectorId ?? 0));
            if (frozen is not null) frozenRetryEvidence[dto.Id] = frozen;
            executions.TryGetValue(taskId, out var summary);
            var currentActive = UnfinishedQueueStatuses.Contains(dto.Status);
            if (summary is not null && summary.ActiveCount > (currentActive ? 1 : 0)) busyAccessJobs.Add(dto.Id);
            resumeBlocks[dto.Id] = AccessResumeBlockReason(relatedTask,
                summary is not null && (summary.NewestId > dto.Id || summary.ActiveCount > (currentActive ? 1 : 0)), completion is not null);
            string? reason;
            if (completion is not null)
                reason = summary is not null && (summary.NewestId > dto.Id || summary.ActiveCount > (currentActive ? 1 : 0))
                    ? AccessRemediationExecutionPolicy.HistoricalExecutionRetryBlockReason : null;
            else if (relatedTask is null
                || relatedTask.Status is not (AccessRemediationStatuses.Failed
                    or AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Approved))
                reason = AccessRemediationExecutionPolicy.TaskStateRetryBlockReason;
            else if (relatedTask.ApprovalCount < relatedTask.RequiredApprovalCount)
                reason = "La operaci\u00f3n todav\u00eda requiere aprobaciones.";
            else
            {
                reason = AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(relatedTask.Status,
                    frozen?.TaskResult ?? (string.IsNullOrWhiteSpace(relatedTask.ResultSummary) ? items[index].ResultJson : relatedTask.ResultSummary), relatedTask.IsDryRunOnly, relatedTask.RemediationType);
                if (reason is null && executions.TryGetValue(relatedTask.Id, out var execution))
                {
                    var currentIsActive = dto.EntityId == relatedTask.Id && dto.Status is (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Queued
                        or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused);
                    if (execution.NewestId > dto.Id || execution.ActiveCount > (currentIsActive ? 1 : 0))
                        reason = AccessRemediationExecutionPolicy.HistoricalExecutionRetryBlockReason;
                }
            }
            var cancelReason = relatedTask is null
                ? "No se pudo resolver la tarea gobernada; no se puede cancelar sin comprobar sus efectos."
                : relatedTask.Status is AccessRemediationStatuses.Running or AccessRemediationStatuses.VerificationPending
                  || (!relatedTask.IsDryRunOnly && relatedTask.ExecutedAt.HasValue && !relatedTask.VerifiedAt.HasValue
                      && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(relatedTask.ResultSummary))
                  || !relatedTask.IsDryRunOnly && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(dto.Attempts, relatedTask.ResultSummary)
                    ? "La tarea gobernada tiene efectos externos sin verificar. Resuelva su estado real antes de cancelar."
                    : null;
            var observeReason = dto.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && dto.Status == ExecutionQueueStatuses.Failed
                ? observationTargets.TryGetValue(taskId, out var target) ? target.BlockReason : ResolveObservationBlockReason(relatedTask, recipients, identities)
                : null;
            result[index] = dto with
            {
                RelatedTaskRemediationType = relatedTask?.RemediationType,
                RelatedTaskRetryBlockReason = reason,
                RelatedTaskCancelBlockReason = cancelReason,
                RelatedTaskObserveBlockReason = observeReason,
                OperationLabel = ExecutionQueueOperationLabels.Resolve(
                    dto.JobType, dto.OperationType, dto.EntityType, dto.PayloadJson, relatedTask?.RemediationType)
            };
        }
        return await WithActionCapabilitiesAsync(items, result, cancellationToken, resumeBlocks, busyAccessJobs, frozenRetryEvidence);
    }

    private async Task<IReadOnlyDictionary<long, BlockingChainResolution>> ResolveBlockingChainsAsync(
        IReadOnlyList<ExecutionQueueItem> items,
        CancellationToken cancellationToken
    )
    {
        const int maximumDepth = 16;
        var origins = items
            .Where(x => UnfinishedQueueStatuses.Contains(x.Status)
                        && x.WaitingForExecutionQueueItemId.HasValue)
            .ToArray();
        if (origins.Length == 0)
        {
            return new Dictionary<long, BlockingChainResolution>();
        }

        var nodes = items.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
        var currentIds = origins.ToDictionary(x => x.Id, x => x.WaitingForExecutionQueueItemId!.Value);
        var chains = origins.ToDictionary(x => x.Id, _ => new List<ExecutionQueueItem>());
        var visited = origins.ToDictionary(x => x.Id, x => new HashSet<long> { x.Id });
        var warnings = new Dictionary<long, string>();

        for (var depth = 1; depth <= maximumDepth && currentIds.Count > 0; depth++)
        {
            var missingIds = currentIds.Values.Where(x => !nodes.ContainsKey(x)).Distinct().ToArray();
            if (missingIds.Length > 0)
            {
                var loaded = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => missingIds.Contains(x.Id))
                    .ToListAsync(cancellationToken);
                foreach (var node in loaded)
                {
                    nodes[node.Id] = node;
                }
            }

            foreach (var originId in currentIds.Keys.ToArray())
            {
                var currentId = currentIds[originId];
                if (!visited[originId].Add(currentId))
                {
                    warnings[originId] = "La cadena de bloqueo contiene un ciclo y no puede resolverse de forma segura.";
                    currentIds.Remove(originId);
                    continue;
                }
                if (!nodes.TryGetValue(currentId, out var node))
                {
                    warnings[originId] = "La cadena de bloqueo referencia un trabajo que ya no está disponible.";
                    currentIds.Remove(originId);
                    continue;
                }

                chains[originId].Add(node);
                if (UnfinishedQueueStatuses.Contains(node.Status)
                    && node.WaitingForExecutionQueueItemId.HasValue)
                {
                    currentIds[originId] = node.WaitingForExecutionQueueItemId.Value;
                }
                else
                {
                    currentIds.Remove(originId);
                }
            }
        }

        foreach (var originId in currentIds.Keys)
        {
            warnings[originId] = $"La cadena de bloqueo supera el límite seguro de {maximumDepth} niveles.";
        }

        var blockerIds = chains.Values.SelectMany(x => x).Select(x => x.Id).Distinct().ToArray();
        IReadOnlyList<ExecutionQueueItem> dependents = blockerIds.Length == 0
            ? Array.Empty<ExecutionQueueItem>()
            : await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && UnfinishedQueueStatuses.Contains(x.Status)
                            && ((x.WaitingForExecutionQueueItemId.HasValue
                                 && blockerIds.Contains(x.WaitingForExecutionQueueItemId.Value))
                                || (x.PredecessorExecutionQueueItemId.HasValue
                                    && blockerIds.Contains(x.PredecessorExecutionQueueItemId.Value))
                                || (x.ParentExecutionQueueItemId.HasValue
                                    && blockerIds.Contains(x.ParentExecutionQueueItemId.Value))))
                .ToListAsync(cancellationToken);

        return origins.ToDictionary(
            origin => origin.Id,
            origin =>
            {
                var chain = chains[origin.Id];
                var complete = !warnings.ContainsKey(origin.Id);
                var projected = chain.Select((node, index) =>
                {
                    var directDependents = dependents
                        .Where(x => x.Id != node.Id
                                    && (x.WaitingForExecutionQueueItemId == node.Id
                                        || x.PredecessorExecutionQueueItemId == node.Id
                                        || x.ParentExecutionQueueItemId == node.Id))
                        .DistinctBy(x => x.Id)
                        .ToArray();
                    return new ExecutionQueueBlockerReferenceDto(
                        node.PublicId,
                        node.JobType,
                        node.OperationType,
                        node.Status,
                        node.EntitySequence,
                        index + 1,
                        complete && index == chain.Count - 1,
                        node.Status == ExecutionQueueStatuses.Paused
                        && node.RequestSource.Equals("SATAxis.AccessChange", StringComparison.OrdinalIgnoreCase))
                    {
                        DirectDependentCount = directDependents.Length,
                        CancellationImpact = DescribeCancellationImpact(node, directDependents)
                    };
                })
                    .ToArray();
                return new BlockingChainResolution(
                    projected,
                    warnings.GetValueOrDefault(origin.Id, string.Empty));
            });
    }

    private static string DescribeCancellationImpact(
        ExecutionQueueItem blocker,
        IReadOnlyList<ExecutionQueueItem> directDependents
    )
    {
        if (directDependents.Count == 0)
        {
            return "No hay trabajos no terminales que dependan directamente de este trabajo.";
        }

        var impacts = new List<string>();
        if (blocker.Status == ExecutionQueueStatuses.Paused
            && blocker.RequestSource.Equals("SATAxis.AccessChange", StringComparison.OrdinalIgnoreCase))
        {
            impacts.Add("Para resolver la causa, abra la tarea gobernada y decida allí; revertir cancela sólo la propuesta todavía no ejecutada.");
        }
        if (directDependents.Any(x => x.ParentExecutionQueueItemId == blocker.Id
                                      && ExecutionQueueTypes.RequiresCompletedParent(x.JobType)))
        {
            impacts.Add("Cancelar el padre no habilita sus hijos: seguirán bloqueados y deberán revisarse o cancelarse explícitamente.");
        }
        if (directDependents.Any(x => x.PredecessorExecutionQueueItemId == blocker.Id))
        {
            impacts.Add("Cancelar el cambio anterior permite que el siguiente revalide su estado base; no aplica la propuesta cancelada.");
        }
        if (directDependents.Any(x => x.WaitingReasonCode == ExecutionQueueWaitingReasonCodes.ResourceBusy))
        {
            impacts.Add(blocker.Status == ExecutionQueueStatuses.Running
                ? "La reserva se libera cuando el Worker confirma la cancelación; luego los trabajos elegibles vuelven a competir por el recurso."
                : "La cancelación libera la reserva y los trabajos elegibles vuelven a competir por el recurso.");
        }
        if (impacts.Count == 0)
        {
            impacts.Add("Cancelar este trabajo puede cambiar la elegibilidad de sus dependientes; revise cada referencia antes de confirmar.");
        }
        return string.Join(' ', impacts.Distinct(StringComparer.Ordinal));
    }

    public async Task<ExecutionQueueItemDto?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var item = await AvailableProductQueries.Queue(_db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters(), _db)
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (item is null) return null;
        var dto = (await ToOperationalDtosAsync([item], cancellationToken))[0];
        dto = await WithTaskReferencesAsync(dto, cancellationToken);
        if (GovernedExecutionQueueJobTypes.Contains(item.JobType)
            || await _db.AccessChangeEntitySnapshots.AsNoTracking().AnyAsync(x => x.ExecutionQueueItemId == item.Id && !x.IsDeleted, cancellationToken)
            || await _db.ApprovalWorkflows.AsNoTracking().AnyAsync(x => x.SourceType == "Model" && x.SourceId == item.PublicId, cancellationToken))
            return dto with { ChangeContext = await TaskChangeContextAsync(item, cancellationToken) };
        var task = item.EntityType != nameof(AccessRemediationTask) || !item.EntityId.HasValue ? null
            : await _db.AccessRemediationTasks.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == item.EntityId.Value && !x.IsDeleted, cancellationToken);
        if (task is not null) return dto with
        {
            ChangeContext = await NotificationContextQuery.ForAccessAsync(_db, task, cancellationToken,
                await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(_currentSysUser?.SysUserId ?? 0, cancellationToken), includeTaskActors: true)
        };
        return item.JobType == ExecutionQueueTypes.ReportGeneration
            || item.EntityId.HasValue && !string.IsNullOrWhiteSpace(item.EntityType)
            || item.RequestedBySysUserId.HasValue || item.CreatedBySysUserId.HasValue || item.ParentExecutionQueueItemId.HasValue
            ? dto with { ChangeContext = await TaskChangeContextAsync(item, cancellationToken) }
            : dto;
    }

    private async Task<SATAxis.Application.Notifications.NotificationContextDto> TaskChangeContextAsync(
        ExecutionQueueItem item, CancellationToken ct)
    {
        var context = await NotificationContextQuery.ForExecutionAsync(_db, item, "", ct, includeTaskActors: true);
        var roles = await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(_currentSysUser?.SysUserId ?? 0, ct);
        return await new NotificationEventSummaryQuery(_db, roles).EnrichTaskResourceAsync(context, item, ct);
    }

    public async Task<PagedResult<ExecutionQueueItemLogDto>> LogsByInternalIdAsync(
        PagedRequest request,
        long? executionQueueItemId = null,
        string? level = null,
        string? status = null,
        string? queueName = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!_db.Database.IsSqlServer())
            return await ReadLogPageAsync(request, executionQueueItemId, level, status, queueName, from, to, cancellationToken);
        return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
            ct => ReadLogPageAsync(request, executionQueueItemId, level, status, queueName, from, to, ct),
            cancellationToken, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);
    }

    private async Task<PagedResult<ExecutionQueueItemLogDto>> ReadLogPageAsync(
        PagedRequest request, long? executionQueueItemId, string? level, string? status,
        string? queueName, DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 300);
        var visibleJobs = AvailableProductQueries.Queue(_db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters(), _db);
        var query = from log in _db.ExecutionQueueItemLogs.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted)
                    join queueItem in _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted)
                        on log.ExecutionQueueItemId equals queueItem.Id into joined
                    from item in joined.DefaultIfEmpty()
                    where item == null || visibleJobs.Any(visible => visible.Id == item.Id)
                    select new { log, item };

        if (executionQueueItemId.HasValue)
        {
            query = query.Where(x => x.log.ExecutionQueueItemId == executionQueueItemId.Value);
        }
        if (!string.IsNullOrWhiteSpace(level))
        {
            query = query.Where(x => x.log.Level == level);
        }
        else if (!executionQueueItemId.HasValue)
        {
            // En el monitor general se ocultan los latidos/progresos técnicos. El detalle de una tarea
            // conserva todo para diagnóstico fino.
            query = query.Where(x => x.log.Level != "Debug");
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.item != null && x.item.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(queueName))
        {
            query = query.Where(x => x.item != null && x.item.QueueName == queueName);
        }
        if (from.HasValue)
        {
            query = query.Where(x => x.log.Timestamp >= from.Value);
        }
        if (to.HasValue)
        {
            query = query.Where(x => x.log.Timestamp <= to.Value);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.log.Message, x => x.log.DetailsJson,
                x => x.item == null ? null : x.item.JobType,
                x => x.item == null ? null : x.item.CorrelationId,
                x => x.item == null ? null : x.item.ErrorMessage);
        }

        var total = await SqlServerSerialQuery.CountAsync(_db, query, cancellationToken);
        var descending = !string.Equals(request.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        query = (request.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "timestamp" => descending
                ? query.OrderByDescending(x => x.log.Timestamp).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.log.Timestamp).ThenBy(x => x.log.Id),
            "level" => descending
                ? query.OrderByDescending(x => x.log.Level).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.log.Level).ThenBy(x => x.log.Id),
            "queuename" => descending
                ? query.OrderByDescending(x => x.item != null ? x.item.QueueName : string.Empty).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.item != null ? x.item.QueueName : string.Empty).ThenBy(x => x.log.Id),
            "message" => descending
                ? query.OrderByDescending(x => x.log.Message).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.log.Message).ThenBy(x => x.log.Id),
            "status" => descending
                ? query.OrderByDescending(x => x.item != null ? x.item.Status : string.Empty).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.item != null ? x.item.Status : string.Empty).ThenBy(x => x.log.Id),
            "lockedbyworkername" => descending
                ? query.OrderByDescending(x => x.item != null ? x.item.LockedByWorkerName : string.Empty).ThenByDescending(x => x.log.Id)
                : query.OrderBy(x => x.item != null ? x.item.LockedByWorkerName : string.Empty).ThenBy(x => x.log.Id),
            _ => query.OrderByDescending(x => x.log.Id),
        };
        var offset = (int)Math.Min(int.MaxValue, (long)(page - 1) * pageSize);
        // Sustituir offset/tamaño al compilar esta selección permite Top N Sort:
        // para diez claves el grant medido bajó de 56 MiB a 1 MiB.
        var keys = await SqlServerSerialQuery.ListAsync(_db,
            query.Skip(offset).Take(pageSize).Select(x => new LogPageKey { Id = x.log.Id }), cancellationToken,
            recompile: true);
        var ids = keys.Select(key => key.Id).ToArray();
        if (ids.Length == 0) return new PagedResult<ExecutionQueueItemLogDto>([], total, page, pageSize);
        // Sólo se hidratan los cuerpos de la página. La selección anterior conserva el orden global.
        var rows = await query.Where(x => ids.Contains(x.log.Id)).Select(x => new ExecutionQueueItemLogDto(
            x.log.Id, x.item == null ? null : x.item.PublicId, x.log.Timestamp, x.log.Level,
            x.log.Message, x.log.DetailsJson, x.item == null ? "" : x.item.QueueName ?? "",
            x.item == null ? "" : x.item.JobType ?? "", x.item == null ? "" : x.item.Status ?? "",
            x.item == null ? "" : x.item.LockedByWorkerName ?? "", x.item == null ? "" : x.item.CorrelationId ?? ""))
            .ToListAsync(cancellationToken);
        var byId = rows.ToDictionary(row => row.InternalId);
        // Una transacción exterior puede usar un aislamiento menor que Snapshot.
        // Una baja entre claves y cuerpos puede retirar una fila; no convertirla en un error.
        var pageRows = new List<ExecutionQueueItemLogDto>(keys.Count);
        foreach (var key in keys)
            if (byId.TryGetValue(key.Id, out var row)) pageRows.Add(row);
        return new PagedResult<ExecutionQueueItemLogDto>(pageRows, total, page, pageSize);
    }

    private sealed class LogPageKey
    {
        public long Id { get; set; }
    }

    public async Task<PagedResult<ExecutionQueueItemLogDto>> LogsByPublicIdAsync(
        PagedRequest request,
        Guid? executionQueueItemId = null,
        string? level = null,
        string? status = null,
        string? queueName = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    )
    {
        long? internalId = null;
        if (executionQueueItemId.HasValue)
        {
            internalId = await ResolveInternalIdAsync(executionQueueItemId.Value, cancellationToken);
            if (!internalId.HasValue)
            {
                var page = Math.Max(1, request.Page);
                var pageSize = Math.Clamp(request.PageSize, 1, 300);
                return new PagedResult<ExecutionQueueItemLogDto>([], 0, page, pageSize);
            }
        }

        return await LogsByInternalIdAsync(request, internalId, level, status, queueName, from, to, cancellationToken);
    }

    public async Task<ExecutionQueueRealtimeBatchDto> RealtimeChangesAsync(
        long? internalAfterLogId,
        int batchSize = 300,
        CancellationToken cancellationToken = default
    )
    {
        var size = Math.Clamp(batchSize, 1, 300);
        var logs = _db.ExecutionQueueItemLogs
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted);

        if (!internalAfterLogId.HasValue)
        {
            var initialCursor = await logs
                .Select(x => (long?)x.Id)
                .MaxAsync(cancellationToken) ?? 0;
            return new ExecutionQueueRealtimeBatchDto(initialCursor, false, [], [], []);
        }

        var upperBound = await logs
            .Where(x => x.Id > internalAfterLogId.Value)
            .Select(x => (long?)x.Id)
            .MaxAsync(cancellationToken) ?? internalAfterLogId.Value;
        var rows = await logs
            .Where(x => x.Id > internalAfterLogId.Value
                        && x.Id <= upperBound)
            .OrderBy(x => x.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new ExecutionQueueRealtimeBatchDto(upperBound, false, [], [], []);
        }

        var hasMore = rows.Count > size;
        var selectedChanges = rows.Take(size).ToArray();
        var itemIds = selectedChanges
            .Select(x => x.ExecutionQueueItemId)
            .Distinct()
            .ToArray();
        var changedItems = await _db.ExecutionQueueItems
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && itemIds.Contains(x.Id))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        // El resumen operativo de cada ancestro depende del estado de todos sus
        // descendientes. Un log escrito por un hijo o nieto debe republicar la
        // operación gobernada exterior que las grillas presentan en sus píldoras.
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(
            _db,
            changedItems,
            cancellationToken);
        var items = ancestors.Values
            .Where(item => !item.IsDeleted)
            .OrderBy(x => x.Id)
            .ToList();
        var itemsById = items.ToDictionary(x => x.Id);
        IReadOnlyList<ExecutionQueueItemDto> itemDtos = items.Count == 0
            ? Array.Empty<ExecutionQueueItemDto>()
            : await ToOperationalDtosAsync(items, cancellationToken);
        // Los eventos Debug despiertan el canal de items para publicar progreso,
        // pero no se exponen como entradas del historial funcional.
        var logDtos = selectedChanges
            .Where(log => log.Level != "Debug")
            .Select(log => ToLogDto(log, itemsById.GetValueOrDefault(log.ExecutionQueueItemId)))
            .ToArray();
        var progressUpdates = selectedChanges
            .Select(log => ToProgressUpdate(log, itemsById.GetValueOrDefault(log.ExecutionQueueItemId)))
            .Where(update => update is not null)
            .Cast<ExecutionQueueProgressUpdateDto>()
            .ToArray();

        return new ExecutionQueueRealtimeBatchDto(
            hasMore ? selectedChanges[^1].Id : upperBound,
            hasMore,
            itemDtos,
            logDtos,
            progressUpdates
        )
        {
            DirectlyChangedOperationIds = changedItems.Select(item => item.PublicId).ToHashSet()
        };
    }

    public async Task<ExecutionQueueMetricsDto> MetricsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var today = new DateTimeOffset(now.Date, TimeSpan.Zero);
        var query = AvailableProductQueries.Queue(_db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), _db);

        var total = await query.CountAsync(cancellationToken);
        var statusCounts = await query.GroupBy(x => x.Status).Select(x => new ExecutionQueueStatusCountDto(x.Key, x.Count())).ToListAsync(cancellationToken);
        var queueCounts = await query.GroupBy(x => new { x.QueueName, x.Status }).Select(x => new ExecutionQueueNameCountDto(x.Key.QueueName, x.Key.Status, x.Count())).ToListAsync(cancellationToken);
        var typeCounts = await query.GroupBy(x => x.JobType).Select(x => new ExecutionQueueGroupMetricDto(x.Key, x.Count())).ToListAsync(cancellationToken);
        var runningItems = await query.Where(x => x.Status == ExecutionQueueStatuses.Running).OrderByDescending(x => x.Id).Take(20).ToListAsync(cancellationToken);
        var pendingItems = await query.Where(x => x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Paused).OrderBy(x => x.PriorityWeight).ThenBy(x => x.AvailableAt).Take(20).ToListAsync(cancellationToken);
        var workerWindow = now.AddMinutes(-2);
        var workers = await _db.WorkerNodes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LastHeartbeatAt >= workerWindow)
            .OrderByDescending(x => x.LastHeartbeatAt)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var queueLastHeartbeat = await query.Where(x => x.LastHeartbeatAt.HasValue).OrderByDescending(x => x.LastHeartbeatAt).Select(x => x.LastHeartbeatAt).FirstOrDefaultAsync(cancellationToken);
        var lastHeartbeat = workers.Count > 0 ? workers.Max(x => (DateTimeOffset?)x.LastHeartbeatAt) : queueLastHeartbeat;
        var workersOnline = workers.Count;
        var durations = await query.Where(x => x.StartedAt.HasValue && x.FinishedAt.HasValue && x.FinishedAt >= today).Select(x => new { x.StartedAt, x.FinishedAt }).Take(500).ToListAsync(cancellationToken);
        var averageDurationSeconds = durations.Count == 0 ? 0 : (int)Math.Round(durations.Average(x => (x.FinishedAt!.Value - x.StartedAt!.Value).TotalSeconds));
        var lastLogRows = await (from log in _db.ExecutionQueueItemLogs.AsNoTracking().IgnoreQueryFilters()
                                 where !log.IsDeleted && log.Level != "Debug"
                                 join queueItem in _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted)
                                     on log.ExecutionQueueItemId equals queueItem.Id into joined
                                 from item in joined.DefaultIfEmpty()
                                 where item == null || query.Any(visible => visible.Id == item.Id)
                                 orderby log.Id descending
                                 select new { log, item })
            .Take(20).ToListAsync(cancellationToken);

        int StatusCount(
            string value
        )
        {
            return statusCounts.FirstOrDefault(x => x.Status == value)?.Count ?? 0;
        }
        var unfinished = UnfinishedQueueStatuses.Sum(StatusCount);
        var completedToday = await query.CountAsync(x => x.Status == ExecutionQueueStatuses.Completed && x.FinishedAt >= today, cancellationToken);
        var failedToday = await query.CountAsync(x => x.Status == ExecutionQueueStatuses.Failed && x.FinishedAt >= today, cancellationToken);
        var cancelledToday = await query.CountAsync(x => x.Status == ExecutionQueueStatuses.Cancelled && x.FinishedAt >= today, cancellationToken);

        return new ExecutionQueueMetricsDto(
            now,
            settings,
            total,
            unfinished,
            StatusCount(ExecutionQueueStatuses.Running),
            StatusCount(ExecutionQueueStatuses.Paused),
            completedToday,
            failedToday,
            StatusCount(ExecutionQueueStatuses.Retry),
            cancelledToday,
            workersOnline,
            lastHeartbeat,
            averageDurationSeconds,
            queueCounts,
            typeCounts,
            statusCounts,
            await ToOperationalDtosAsync(runningItems, cancellationToken),
            await ToOperationalDtosAsync(pendingItems, cancellationToken),
            lastLogRows.Select(x => ToLogDto(x.log, x.item)).ToList(),
            workers.Select(ToWorkerNodeDto).ToList());
    }

    public async Task<WorkerRuntimeSettingsDto> GetSettingsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var map = await ReadParametersAsync(cancellationToken, readCommitted: true);
        map = await EnsureSettingsCompatibilityAsync(map, cancellationToken);
        var threads = ReadInt(map, "ExecutionQueueWorkerThreads", 4, 1, 32);
        var pollSeconds = ReadInt(map, "ExecutionQueuePollingSeconds", 20, 1, 300);
        var lockMinutes = ReadInt(map, "ExecutionQueueLockMinutes", 10, 1, 240);
        var paused = ReadBool(map, "ExecutionQueuePaused", false);
        var logLevel = ReadString(map, "ExecutionQueueItemLogLevel", "Information");
        var version = ReadLong(map, "ExecutionQueueSettingsVersion", 1, 1, long.MaxValue);
        var enabledQueues = ReadCsv(map, "ExecutionQueueEnabledQueues", DefaultQueues);
        var queues = DefaultQueues.Select(queue => new WorkerQueueSettingDto(
            queue,
            enabledQueues.Contains(queue) || queue == ExecutionQueueNames.ReportViews
                && enabledQueues.Contains(ExecutionQueueNames.Reports)
                && !map.ContainsKey(QueueKey(queue, "MaxConcurrency")),
            ReadInt(map, QueueKey(queue, "MaxConcurrency"), DefaultConcurrency(queue), 1, 32),
            ReadInt(map, QueueKey(queue, "PriorityWeight"), DefaultPriority(queue), 1, 1000),
            ReadInt(map, QueueKey(queue, "MaxAttempts"), 3, 1, 20),
            ReadInt(map, QueueKey(queue, "RetryDelaySeconds"), DefaultRetryDelaySeconds(queue), 1, 86400),
            ReadInt(map, QueueKey(queue, "TimeoutMinutes"), DefaultTimeoutMinutes(queue), 1, 1440)
        )).ToList();
        return new WorkerRuntimeSettingsDto(threads, pollSeconds, lockMinutes, paused, logLevel, version, queues);
    }

    public Task<WorkerRuntimeSettingsDto> UpdateSettingsAsync(
        PutWorkerSettingsRequest request,
        CancellationToken cancellationToken = default
    )
        => _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ct => UpdateSettingsCoreAsync(request, ct), cancellationToken, IsolationLevel.Serializable)
            : UpdateSettingsCoreAsync(request, cancellationToken);

    private async Task<WorkerRuntimeSettingsDto> UpdateSettingsCoreAsync(PutWorkerSettingsRequest request, CancellationToken cancellationToken)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        await AcquireSettingsClaimLockAsync(cancellationToken);
        var current = await GetSettingsAsync(cancellationToken);
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            throw new ResourceVersionConflictException("La configuración del Worker cambió. Recargue y revise la edición.");
        var queues = request.Queues.Select(queue => queue.ToDto()).OrderBy(queue => queue.QueueName, StringComparer.Ordinal).ToArray();
        var proposed = new WorkerRuntimeSettingsDto(request.Threads, request.PollIntervalSeconds, request.LockMinutes,
            current.Paused, request.LogLevel, current.ConfigVersion, queues);
        var intent = PartialUpdateContract<PutWorkerSettingsRequest>.Describe(PutWorkerSettingsRequest.From(current),
            PutWorkerSettingsRequest.From(proposed), new JsonSerializerOptions(JsonSerializerDefaults.Web), request.RequestedProperties);
        if (intent.ChangedProperties.Count == 0) return current;
        var audit = _audit ?? throw new InvalidOperationException("La auditoría de configuración del Worker no está disponible.");
        if (!queues.Single(queue => queue.QueueName == ExecutionQueueNames.Imports).Enabled
            && await _db.ExecutionQueueItems.AnyAsync(item => TestDataScenarioJobTypes.Contains(item.JobType)
                && UnfinishedQueueStatuses.Contains(item.Status), cancellationToken))
            throw new InvalidOperationException("La cola Importaciones no puede deshabilitarse mientras procesa el escenario de datos.");
        var threads = request.Threads;
        var polling = request.PollIntervalSeconds;
        var lockMinutes = request.LockMinutes;
        var logLevel = request.LogLevel;

        await UpsertParameterAsync("ExecutionQueueWorkerThreads", threads.ToString(), "Number", "Worker", "Threads globales activos del SATAxis Worker.", cancellationToken);
        await UpsertParameterAsync("ExecutionQueuePollingSeconds", polling.ToString(), "Number", "Worker", "Intervalo de lectura de cola en segundos.", cancellationToken);
        await UpsertParameterAsync("ExecutionQueueLockMinutes", lockMinutes.ToString(), "Number", "Worker", "Minutos de bloqueo de trabajo tomado por un Worker.", cancellationToken);
        await UpsertParameterAsync("ExecutionQueueItemLogLevel", logLevel, "String", "Worker", "Nivel operativo de log del Worker.", cancellationToken);
        await UpsertParameterAsync("ExecutionQueueEnabledQueues", string.Join(',', queues.Where(x => x.Enabled).Select(x => x.QueueName)), "String", "Worker", "Colas habilitadas para procesamiento batch.", cancellationToken);
        foreach (var queue in queues)
        {
            await UpsertParameterAsync(QueueKey(queue.QueueName, "MaxConcurrency"), Math.Clamp(queue.MaxConcurrency, 1, 32).ToString(), "Number", "Worker", $"Concurrencia máxima de la cola {queue.QueueName}.", cancellationToken);
            await UpsertParameterAsync(QueueKey(queue.QueueName, "PriorityWeight"), Math.Clamp(queue.PriorityWeight, 1, 1000).ToString(), "Number", "Worker", $"Prioridad de la cola {queue.QueueName}; menor valor ejecuta antes.", cancellationToken);
            await UpsertParameterAsync(QueueKey(queue.QueueName, "MaxAttempts"), Math.Clamp(queue.MaxAttempts, 1, 20).ToString(), "Number", "Worker", $"Reintentos máximos de la cola {queue.QueueName}.", cancellationToken);
            await UpsertParameterAsync(QueueKey(queue.QueueName, "RetryDelaySeconds"), Math.Clamp(queue.RetryDelaySeconds, 1, 86400).ToString(), "Number", "Worker", $"Espera entre reintentos de la cola {queue.QueueName}.", cancellationToken);
            await UpsertParameterAsync(QueueKey(queue.QueueName, "TimeoutMinutes"), Math.Clamp(queue.TimeoutMinutes, 1, 1440).ToString(), "Number", "Worker", $"Minutos máximos sin heartbeat ni progreso antes de recuperar un trabajo de la cola {queue.QueueName}.", cancellationToken);
        }

        await IncrementSettingsVersionAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        var saved = await GetSettingsAsync(cancellationToken);
        await audit.WriteChangeAsync("Update", "WorkerSettings", null, current, saved,
            new { Intent = intent }, cancellationToken: cancellationToken);
        return saved;
    }

    public Task<WorkerRuntimeSettingsDto> PauseGlobalAsync(string reason, CancellationToken cancellationToken = default)
        => _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ct => PauseGlobalCoreAsync(reason, ct), cancellationToken, IsolationLevel.Serializable)
            : PauseGlobalCoreAsync(reason, cancellationToken);

    private async Task<WorkerRuntimeSettingsDto> PauseGlobalCoreAsync(string reason, CancellationToken cancellationToken)
    {
        var audit = _audit ?? throw new InvalidOperationException("La auditoría de configuración del Worker no está disponible.");
        await AcquireSettingsClaimLockAsync(cancellationToken);
        var current = await GetSettingsAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var operationReason = OperationReasonRules.NormalizeAndValidate(reason, generalReasonMode) ?? string.Empty;
        var normalizedReason = $"Pausa global: {operationReason}";
        await UpsertParameterAsync("ExecutionQueuePaused", "true", "Boolean", "Worker", "Pausa global del procesamiento batch.", cancellationToken);

        var activeItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && !x.CancelRequested
                        && !x.PauseRequested
                        && (x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var controlNoticeId = Guid.NewGuid();
        foreach (var item in activeItems)
        {
            ManualControlNoticeRequest.Add(_db, item, controlNoticeId, resume: false);
            item.PauseRequested = true;
            item.PausedAt = now;
            item.PauseReason = normalizedReason;
            item.LastProgressAt = now;
            item.ProgressMessage = item.Status == ExecutionQueueStatuses.Running ? "Pausa global solicitada" : "Pausado por pausa global del Worker";
            if (item.Status != ExecutionQueueStatuses.Running)
            {
                item.Status = ExecutionQueueStatuses.Paused;
                item.LockedUntil = null;
                item.LockedByWorkerName = string.Empty;
                await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.Paused, null, cancellationToken);
            }
            await AddLogAsync(item.Id, "Warning", "Pausa global aplicada al trabajo batch.", normalizedReason, cancellationToken);
        }

        await IncrementSettingsVersionAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        var saved = await GetSettingsAsync(cancellationToken);
        await audit.WriteCapturedChangeAsync("Pause", "WorkerSettings", null, current, saved,
            new { AffectedWorkCount = activeItems.Count }, justification: operationReason,
            required: generalReasonMode == OperationReasonMode.Required,
            cancellationToken: cancellationToken, message: "Se solicitó la pausa global del Worker.");
        return saved;
    }

    public Task<WorkerRuntimeSettingsDto> ResumeGlobalAsync(string reason, CancellationToken cancellationToken = default)
        => _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ct => ResumeGlobalCoreAsync(reason, ct), cancellationToken, IsolationLevel.Serializable)
            : ResumeGlobalCoreAsync(reason, cancellationToken);

    private async Task<WorkerRuntimeSettingsDto> ResumeGlobalCoreAsync(string reason, CancellationToken cancellationToken)
    {
        var audit = _audit ?? throw new InvalidOperationException("La auditoría de configuración del Worker no está disponible.");
        await AcquireSettingsClaimLockAsync(cancellationToken);
        var current = await GetSettingsAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var normalizedReason = OperationReasonRules.NormalizeAndValidate(reason, generalReasonMode) ?? string.Empty;
        await UpsertParameterAsync("ExecutionQueuePaused", "false", "Boolean", "Worker", "Pausa global del procesamiento batch.", cancellationToken);

        var globallyPausedItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Running)
                        && x.PauseRequested
                        && x.PauseReason.StartsWith("Pausa global: "))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var retainedWorkCount = 0;
        var controlNoticeId = Guid.NewGuid();
        foreach (var item in globallyPausedItems)
        {
            var block = await ResolveQueueResumeBlockReasonAsync(item, cancellationToken);
            if (item.CancelRequested) block = "El trabajo tiene una cancelación solicitada.";
            if (AccessRemediationExecutionPolicy.IsExternalPrerequisite(item.WaitingReasonCode))
                block ??= "La ejecución espera resolver un requisito externo desde su tarea gobernada.";
            if (block is not null)
            {
                retainedWorkCount++;
                await AddLogAsync(item.Id, "Warning", "Se conservó la pausa del trabajo al reactivar el Worker.", block, cancellationToken);
                continue;
            }
            ManualControlNoticeRequest.Add(_db, item, controlNoticeId, resume: true);
            item.PauseRequested = false;
            item.PausedAt = null;
            item.PauseReason = string.Empty;
            // Retirar una orden todavía no reconocida no libera la reserva ni
            // permite que otro ejecutor tome un trabajo que sigue en curso.
            if (item.Status == ExecutionQueueStatuses.Paused)
            {
                if (item.Attempts > 0) AuthorizeAdditionalAttempt(item);
                item.LockedUntil = null;
                item.LockedByWorkerName = string.Empty;
                item.Status = item.AvailableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
                await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.PendingExecution, null, cancellationToken);
            }
            item.ProgressMessage = "Reanudado por reactivación global del Worker";
            item.LastProgressAt = now;
            await AddLogAsync(item.Id, "Information", "Trabajo reanudado por reactivación global del Worker.", normalizedReason, cancellationToken);
        }

        await IncrementSettingsVersionAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        var saved = await GetSettingsAsync(cancellationToken);
        await audit.WriteCapturedChangeAsync("Resume", "WorkerSettings", null, current, saved,
            new { AffectedWorkCount = globallyPausedItems.Count - retainedWorkCount, RetainedWorkCount = retainedWorkCount }, justification: normalizedReason,
            required: generalReasonMode == OperationReasonMode.Required,
            cancellationToken: cancellationToken, message: "Se solicitó la reanudación global del Worker.");
        return saved;
    }

    public Task<WorkerRuntimeSettingsDto> ReloadConfigurationAsync(string reason, CancellationToken cancellationToken = default)
        => _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ct => ReloadConfigurationCoreAsync(reason, ct), cancellationToken, IsolationLevel.Serializable)
            : ReloadConfigurationCoreAsync(reason, cancellationToken);

    private async Task<WorkerRuntimeSettingsDto> ReloadConfigurationCoreAsync(string reason, CancellationToken cancellationToken)
    {
        var audit = _audit ?? throw new InvalidOperationException("La auditoría de configuración del Worker no está disponible.");
        await AcquireSettingsClaimLockAsync(cancellationToken);
        var current = await GetSettingsAsync(cancellationToken);
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var normalizedReason = OperationReasonRules.NormalizeAndValidate(reason, generalReasonMode) ?? string.Empty;
        await IncrementSettingsVersionAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        var saved = await GetSettingsAsync(cancellationToken);
        await audit.WriteCapturedChangeAsync("Reload", "WorkerSettings", null, current, saved,
            new { AffectedWorkCount = 0 }, justification: normalizedReason,
            required: generalReasonMode == OperationReasonMode.Required,
            cancellationToken: cancellationToken, message: "Se solicitó recargar la configuración del Worker.");
        return saved;
    }

    public async Task<PagedResult<WorkerControlCommandDto>> ControlCommandsAsync(
        PagedRequest request,
        string? status = null,
        string? commandType = null,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var query = _db.WorkerControlCommands.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(x => x.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(commandType))
        {
            query = query.Where(x => x.CommandType == commandType);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.CommandType, x => x.Status, x => x.TargetWorkerName,
                x => x.Reason, x => x.ResultMessage, x => x.ErrorMessage);
        }

        var total = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = request.SortBy?.Trim().ToLowerInvariant() switch
        {
            "requestedat" => descending ? query.OrderByDescending(x => x.RequestedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.RequestedAt).ThenBy(x => x.Id),
            "acknowledgedat" => descending ? query.OrderBy(x => x.AcknowledgedAt == null).ThenByDescending(x => x.AcknowledgedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.AcknowledgedAt == null).ThenBy(x => x.AcknowledgedAt).ThenBy(x => x.Id),
            "completedat" => descending ? query.OrderBy(x => x.CompletedAt == null).ThenByDescending(x => x.CompletedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.CompletedAt == null).ThenBy(x => x.CompletedAt).ThenBy(x => x.Id),
            "targetworkername" => descending ? query.OrderBy(x => x.TargetWorkerName == null || x.TargetWorkerName == "").ThenByDescending(x => x.TargetWorkerName).ThenBy(x => x.Id) : query.OrderBy(x => x.TargetWorkerName == null || x.TargetWorkerName == "").ThenBy(x => x.TargetWorkerName).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Id),
        };
        if (string.Equals(request.SortBy, "commandType", StringComparison.OrdinalIgnoreCase))
        {
            System.Linq.Expressions.Expression<Func<WorkerControlCommand, string>> commandLabel = command =>
                command.CommandType == "Reload" || command.CommandType == "reload" || command.CommandType == "ReloadConfiguration" ? "Aplicar configuración"
                : command.CommandType == "Pause" || command.CommandType == "pause" ? "Pausar procesamiento"
                : command.CommandType == "Resume" || command.CommandType == "resume" ? "Reanudar procesamiento"
                : command.CommandType == "RestartService" || command.CommandType == "restart-service" ? "Reinicio seguro"
                : command.CommandType == "StopService" ? "Detener servicio"
                : command.CommandType;
            var presentFirst = query.OrderBy(x => x.CommandType == null || x.CommandType == "");
            ordered = (descending ? presentFirst.ThenByDescending(commandLabel) : presentFirst.ThenBy(commandLabel)).ThenBy(x => x.Id);
        }
        if (string.Equals(request.SortBy, "status", StringComparison.OrdinalIgnoreCase))
        {
            var selector = OperationalStatusLabel<WorkerControlCommand>();
            var presentFirst = query.OrderBy(x => x.Status == null || x.Status == "");
            ordered = (descending ? presentFirst.ThenByDescending(selector) : presentFirst.ThenBy(selector)).ThenBy(x => x.Id);
        }
        var rows = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, rows, cancellationToken);
        return new PagedResult<WorkerControlCommandDto>(rows.Select(row => ToControlCommandDto(row, auditUsers)).ToList(), total, page, pageSize);
    }

    public Task<WorkerControlCommandDto> RequestControlCommandAsync(
        RequestWorkerControlCommandRequest request,
        CancellationToken cancellationToken = default
    ) => _db.Database.IsRelational()
        ? SataxisEfTransaction.ExecuteAsync(_db,
            ct => RequestControlCommandCoreAsync(request, ct), cancellationToken, IsolationLevel.Serializable)
        : RequestControlCommandCoreAsync(request, cancellationToken);

    private async Task<WorkerControlCommandDto> RequestControlCommandCoreAsync(
        RequestWorkerControlCommandRequest request, CancellationToken cancellationToken)
    {
        var commandType = Normalize(request.CommandType, WorkerControlCommandTypes.ReloadConfiguration);
        var supportedCommand = string.Equals(commandType, WorkerControlCommandTypes.ReloadConfiguration, StringComparison.OrdinalIgnoreCase)
            || string.Equals(commandType, WorkerControlCommandTypes.RestartService, StringComparison.OrdinalIgnoreCase)
            || string.Equals(commandType, WorkerControlCommandTypes.StopService, StringComparison.OrdinalIgnoreCase);
        if (!supportedCommand)
        {
            throw new InvalidOperationException("Tipo de comando de Worker no soportado.");
        }
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var operationReason = OperationReasonRules.NormalizeAndValidate(request.Reason, generalReasonMode) ?? string.Empty;

        var command = new WorkerControlCommand
        {
            CommandType = commandType,
            Status = WorkerControlCommandStatuses.Requested,
            RequestedBySysUserId = await ResolveCurrentSysUserIdAsync(cancellationToken),
            RequestedAt = DateTimeOffset.UtcNow,
            Reason = operationReason,
            DetailsJson = NormalizeJson(request.DetailsJson)
        };

        _db.WorkerControlCommands.Add(command);
        await _db.SaveChangesAsync(cancellationToken);
        if (_audit is not null)
            await _audit.WriteCapturedOperationReasonAsync("RequestWorkerControlCommand", nameof(WorkerControlCommand), null,
                newValues: new { command.Id, command.CommandType, command.DetailsJson }, justification: operationReason,
                required: generalReasonMode == OperationReasonMode.Required, cancellationToken: cancellationToken,
                module: "Worker", category: "Control", message: "Se solicitó un comando de control del Worker.");
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, new[] { command }, cancellationToken);
        return ToControlCommandDto(command, auditUsers);
    }

    public Task<WorkerControlCommandDto?> ClaimControlCommandAsync(
        string workerName,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedWorker = Normalize(workerName, Environment.MachineName);
        return SataxisEfTransaction.ExecuteAsync<WorkerControlCommandDto?>(
            _db,
            async ct =>
            {
                var now = DateTimeOffset.UtcNow;
                var running = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running, ct);
                if (running)
                {
                    return null;
                }

                var command = await _db.WorkerControlCommands.IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.Status == WorkerControlCommandStatuses.Requested)
                    .OrderBy(x => x.RequestedAt)
                    .ThenBy(x => x.Id)
                    .FirstOrDefaultAsync(ct);
                if (command is null)
                {
                    return null;
                }

                command.Status = WorkerControlCommandStatuses.Acknowledged;
                command.AcknowledgedAt = now;
                command.TargetWorkerName = normalizedWorker;
                command.ResultMessage = "Comando tomado por Worker en punto seguro.";
                await _db.SaveChangesAsync(ct);
                var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, new[] { command }, ct);
                return ToControlCommandDto(command, auditUsers);
            },
            cancellationToken,
            IsolationLevel.Serializable);
    }

    public async Task<WorkerControlCommandDto?> CompleteControlCommandByInternalIdAsync(
        long id,
        CompleteWorkerControlCommandRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var command = await _db.WorkerControlCommands.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (command is null)
        {
            return null;
        }
        command.Status = request.Success ? WorkerControlCommandStatuses.Completed : WorkerControlCommandStatuses.Failed;
        command.CompletedAt = DateTimeOffset.UtcNow;
        command.ResultMessage = Normalize(request.ResultMessage, request.Success ? "Comando completado." : string.Empty);
        command.ErrorMessage = Normalize(request.ErrorMessage);
        await _db.SaveChangesAsync(cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, new[] { command }, cancellationToken);
        return ToControlCommandDto(command, auditUsers);
    }

    public async Task<int> RecoverStaleRunningItemsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var settings = await GetSettingsAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var heartbeatGrace = TimeSpan.FromSeconds(Math.Max(60, Math.Min(300, settings.LockMinutes * 30)));
        var workerWindow = now.AddSeconds(-Math.Max(60, settings.PollIntervalSeconds * 4));
        var activeOwners = await _db.WorkerNodes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.LastHeartbeatAt >= workerWindow
                        && x.ActiveThreads > 0
                        && x.Status == "Running")
            .Select(x => x.WorkerName)
            .ToListAsync(cancellationToken);
        var activeOwnerSet = activeOwners.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidates = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.Status == ExecutionQueueStatuses.Running
                        && x.LockedUntil.HasValue
                        && x.LockedUntil.Value <= now)
            .OrderBy(x => x.LockedUntil)
            .Take(100)
            .ToListAsync(cancellationToken);

        var changed = 0;
        foreach (var item in candidates)
        {
            var heartbeatExpired = !item.LastHeartbeatAt.HasValue || item.LastHeartbeatAt.Value <= now.Subtract(heartbeatGrace);
            var ownerStillProcessing = !string.IsNullOrWhiteSpace(item.LockedByWorkerName) && activeOwnerSet.Contains(item.LockedByWorkerName);
            if (!heartbeatExpired || ownerStillProcessing)
            {
                continue;
            }

            var completionPending = ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson);
            var outcome = completionPending ? null : await PreserveRemediationOutcomeDuringControlAsync(item,
                new(false, item.ResultJson), cancellationToken, leaseLost: true);
            if (completionPending)
                RecoverPendingCompletion(item, now, now.AddSeconds(settings.Queues.FirstOrDefault(x => x.QueueName == item.QueueName)?.RetryDelaySeconds
                    ?? DefaultRetryDelaySeconds(item.QueueName)));
            else if (outcome is not null)
            {
                ApplyRecoveredRemediationOutcome(item, outcome, now,
                    now.AddSeconds(settings.Queues.FirstOrDefault(x => x.QueueName == item.QueueName)?.RetryDelaySeconds
                        ?? DefaultRetryDelaySeconds(item.QueueName)));
                await TryReconcileTerminalAccessRemediationFailureAsync(item, item.ErrorMessage, cancellationToken, preserveQueueOutcome: true);
            }
            else if (item.CancelRequested)
            {
                item.Status = ExecutionQueueStatuses.Cancelled;
                item.FinishedAt = now;
                item.ProgressMessage = "Cancelado por recuperación operativa";
                item.ErrorMessage = Normalize(item.CancelReason, "Cancelado por recuperación operativa del Worker");
            }
            else if (item.PauseRequested)
            {
                item.Status = ExecutionQueueStatuses.Paused;
                item.FinishedAt = null;
                item.ProgressMessage = "Pausado por recuperación operativa";
            }
            else if (item.Attempts < item.MaxAttempts)
            {
                var queueSetting = settings.Queues.FirstOrDefault(x => string.Equals(x.QueueName, item.QueueName, StringComparison.OrdinalIgnoreCase));
                item.Status = ExecutionQueueStatuses.Retry;
                item.AvailableAt = now.AddSeconds(queueSetting?.RetryDelaySeconds ?? 120);
                item.ProgressMessage = "El Worker perdió la reserva; se programó un reintento seguro";
                item.ErrorMessage = "La reserva venció y el Worker propietario dejó de informar actividad.";
            }
            else
            {
                item.Status = ExecutionQueueStatuses.Failed;
                item.FinishedAt = now;
                item.ProgressMessage = "Finalizado con error después de perder la reserva";
                item.ErrorMessage = "El Worker propietario dejó de informar actividad y se agotaron los reintentos.";
            }

            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            item.LastProgressAt = now;
            await UpdateAccessChangeSnapshotAsync(item.Id, SnapshotStatusForQueueStatus(item.Status), null, cancellationToken);
            await AddLogAsync(
                item.Id,
                "Warning",
                "El trabajo fue recuperado porque el Worker propietario dejó de informar actividad.",
                JsonSerializer.Serialize(new { motivo = item.ErrorMessage, accion = item.Status == ExecutionQueueStatuses.Retry ? "Reintento programado" : item.Status }),
                cancellationToken);
            changed++;
        }

        if (changed > 0 && !await TrySaveRecoveryChangesAsync(cancellationToken))
        {
            return 0;
        }
        return changed;
    }

    public async Task RegisterWorkerHeartbeatAsync(
        string workerName,
        int configuredThreads,
        int activeThreads,
        string status,
        long configVersion,
        CancellationToken cancellationToken = default
    )
    {
        var now = DateTimeOffset.UtcNow;
        var normalizedWorker = Normalize(workerName, Environment.MachineName);
        var normalizedStatus = Normalize(status, activeThreads > 0 ? "Running" : "Idle");
        var threads = Math.Max(0, configuredThreads);
        var active = Math.Max(0, activeThreads);
        var version = Math.Max(1, configVersion);
        var details = $"{{\"activeThreads\":{active},\"configuredThreads\":{threads},\"configVersion\":{version}}}";

        // Varios scopes del mismo Worker publican su estado en paralelo. Esta fila
        // es telemetría: un UPDATE atómico evita competir por su RowVersion.
        if (_db.Database.IsRelational())
        {
            Task<int> UpdateExistingAsync() => _db.WorkerNodes.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.WorkerName == normalizedWorker)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.MachineName, Environment.MachineName)
                    .SetProperty(x => x.ServiceVersion, ProductVersion.BuildIdentity)
                    .SetProperty(x => x.Status, normalizedStatus)
                    .SetProperty(x => x.ConfiguredThreads, threads)
                    .SetProperty(x => x.ActiveThreads, active)
                    .SetProperty(x => x.ConfigVersion, version)
                    .SetProperty(x => x.LastHeartbeatAt, x => x.LastHeartbeatAt > now ? x.LastHeartbeatAt : now)
                    .SetProperty(x => x.DetailsJson, details)
                    .SetProperty(x => x.UpdatedAt, (DateTimeOffset?)now), cancellationToken);
            if (await UpdateExistingAsync() != 0)
            {
                return;
            }

            var newNode = new WorkerNode
            {
                WorkerName = normalizedWorker,
                MachineName = Environment.MachineName,
                ServiceVersion = ProductVersion.BuildIdentity,
                Status = normalizedStatus,
                ConfiguredThreads = threads,
                ActiveThreads = active,
                ConfigVersion = version,
                LastHeartbeatAt = now,
                StartedAt = now,
                DetailsJson = details
            };
            _db.WorkerNodes.Add(newNode);
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex) when (ex.GetBaseException() is SqlException { Number: 2601 or 2627 })
            {
                // Otro scope creó el nodo después del UPDATE inicial.
                _db.Entry(newNode).State = EntityState.Detached;
                if (await UpdateExistingAsync() != 0)
                {
                    return;
                }
                throw;
            }
        }

        var node = await _db.WorkerNodes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.WorkerName == normalizedWorker, cancellationToken);
        if (node is null)
        {
            node = new WorkerNode
            {
                WorkerName = normalizedWorker,
                MachineName = Environment.MachineName,
                StartedAt = now
            };
            _db.WorkerNodes.Add(node);
        }

        node.MachineName = Environment.MachineName;
        node.ServiceVersion = ProductVersion.BuildIdentity;
        node.Status = normalizedStatus;
        node.ConfiguredThreads = threads;
        node.ActiveThreads = active;
        node.ConfigVersion = version;
        node.LastHeartbeatAt = now;
        node.DetailsJson = details;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ExecutionQueueItemDto?> ClaimNextAsync(
        string workerName,
        TimeSpan lockDuration,
        CancellationToken cancellationToken = default
    )
    {
        var settings = await GetSettingsAsync(cancellationToken);
        if (settings.Paused)
        {
            return null;
        }

        var enabledQueues = settings.Queues.Where(x => x.Enabled).Select(x => x.QueueName).ToArray();
        if (enabledQueues.Length == 0)
        {
            return null;
        }

        // Sin candidatos ni trabajos en ejecución, no hay reservas que recuperar.
        // La lectura es sólo una salida rápida: el reclamo real sigue transaccional.
        var probeNow = DateTimeOffset.UtcNow;
        var hasRunningWork = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running, cancellationToken);
        var hasWork = hasRunningWork || await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                && (x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Retry)
                && enabledQueues.Contains(x.QueueName)
                && x.AvailableAt <= probeNow
                && (!x.LockedUntil.HasValue || x.LockedUntil.Value <= probeNow)
                && !x.CancelRequested
                && !x.PauseRequested, cancellationToken);
        if (!hasWork)
        {
            return null;
        }

        var normalizedWorker = Normalize(workerName, Environment.MachineName);

        var ownsClaimTransaction = _db.Database.CurrentTransaction is null;
        try
        {
        return await SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(
            _db,
            async ct =>
            {
                if (!await TryAcquireClaimLockAsync(ct))
                {
                    return null;
                }

                // La configuración pudo cambiar mientras se esperaba el reclamo.
                // Usar sus límites vigentes bajo la misma reserva que serializa
                // todos los consumidores, también durante un drenaje de capacidad.
                settings = await GetSettingsAsync(ct);
                if (settings.Paused) return null;
                enabledQueues = settings.Queues.Where(x => x.Enabled).Select(x => x.QueueName).ToArray();
                if (enabledQueues.Length == 0) return null;

                var claimNow = DateTimeOffset.UtcNow;
                if (!await RecoverTimedOutWorkAsync(settings, claimNow, ct))
                {
                    return null;
                }
                var identityFailure = new AccessRemediationIdentityFailureService(_db);
                claimNow = DateTimeOffset.UtcNow;
                var runningReservations = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && x.Status == ExecutionQueueStatuses.Running)
                    .OrderBy(x => x.Id)
                    .ToListAsync(ct);
                if (runningReservations.Count >= settings.Threads)
                    return null;
                ModelChangeAdmissionGuard.Effect[]? externalEffects = null;
                var reconstructed = new Dictionary<long, IReadOnlyList<QueueResourceKey>>();
                var testDataScenarioOperationActive = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .AnyAsync(x => !x.IsDeleted
                                   && TestDataScenarioJobTypes.Contains(x.JobType)
                                   && UnfinishedQueueStatuses.Contains(x.Status), ct);
                var candidateIds = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry)
                                && enabledQueues.Contains(x.QueueName)
                                && (!testDataScenarioOperationActive || TestDataScenarioJobTypes.Contains(x.JobType))
                                && x.AvailableAt <= claimNow
                                && (!x.LockedUntil.HasValue || x.LockedUntil.Value <= claimNow)
                                && !x.CancelRequested
                                && !x.PauseRequested)
                    .OrderBy(x => x.PriorityWeight)
                    .ThenBy(x => x.AvailableAt)
                    .ThenBy(x => x.Id)
                    .Select(x => x.Id)
                    .ToListAsync(ct);

                var waitingStateChanged = false;
                foreach (var candidateIdBatch in candidateIds.Chunk(200))
                {
                    var candidates = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                        .Where(x => candidateIdBatch.Contains(x.Id))
                        .OrderBy(x => x.PriorityWeight)
                        .ThenBy(x => x.AvailableAt)
                        .ThenBy(x => x.Id)
                        .ToListAsync(ct);
                    var parentIds = candidates
                        .Where(x => ExecutionQueueTypes.RequiresCompletedParent(x.JobType)
                                    && x.ParentExecutionQueueItemId.HasValue)
                        .Select(x => x.ParentExecutionQueueItemId!.Value)
                        .Distinct()
                        .ToArray();
                    var incompleteParents = parentIds.Length == 0
                        ? new Dictionary<long, ExecutionQueueItem>()
                        : await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                            .Where(x => parentIds.Contains(x.Id)
                                        && !x.IsDeleted
                                        && x.Status != ExecutionQueueStatuses.Completed)
                            .ToDictionaryAsync(x => x.Id, ct);
                    foreach (var item in candidates)
                    {
                        var dependency = await WaitForApplicationModelDependenciesAsync(item, claimNow, ct);
                        waitingStateChanged |= dependency.Changed;
                        if (dependency.Blocked) continue;
                        var accountPreparation = await WaitForLogicalAccountPreparationAsync(item, claimNow, ct);
                        waitingStateChanged |= accountPreparation.Changed;
                        if (accountPreparation.Blocked) continue;
                        if (await WaitForPersonDeletionAsync(item, ct)) continue;
                        var runningOutsideTestDataScenario = TestDataScenarioJobTypes.Contains(item.JobType)
                            ? runningReservations.FirstOrDefault(x => !TestDataScenarioJobTypes.Contains(x.JobType))
                            : null;
                        if (runningOutsideTestDataScenario is not null)
                        {
                            var waitingMessage = $"En espera de que finalice {WorkPublicReference(runningOutsideTestDataScenario)} antes de iniciar la operación exclusiva de datos de prueba.";
                            var blockerChanged = item.WaitingForExecutionQueueItemId != runningOutsideTestDataScenario.Id
                                                 || !string.Equals(item.WaitingForResource, "escenario de datos de prueba", StringComparison.Ordinal)
                                                 || !string.Equals(item.WaitingReasonCode, ExecutionQueueWaitingReasonCodes.ResourceBusy, StringComparison.Ordinal)
                                                 || !string.Equals(item.ProgressMessage, waitingMessage, StringComparison.Ordinal);
                            if (blockerChanged)
                            {
                                item.WaitingForExecutionQueueItemId = runningOutsideTestDataScenario.Id;
                                item.WaitingForResource = "escenario de datos de prueba";
                                item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ResourceBusy;
                                item.ProgressMessage = waitingMessage;
                                item.LastProgressAt = claimNow;
                                await AddLogAsync(
                                    item.Id,
                                    "Information",
                                    waitingMessage,
                                    JsonSerializer.Serialize(new
                                    {
                                        trabajoBloqueadorId = runningOutsideTestDataScenario.Id,
                                        recurso = "escenario de datos de prueba"
                                    }),
                                    ct);
                                waitingStateChanged = true;
                            }
                            continue;
                        }
                        if (item.ParentExecutionQueueItemId.HasValue
                            && incompleteParents.TryGetValue(item.ParentExecutionQueueItemId.Value, out var incompleteParent)
                            && !await IsPersonDeletionRetirementChildAsync(item, incompleteParent, ct))
                        {
                            var waitingMessage = UnfinishedQueueStatuses.Contains(incompleteParent.Status)
                                ? "En espera de que finalice correctamente el trabajo padre antes de ejecutar la operación de acceso."
                                : $"El trabajo padre terminó con estado {incompleteParent.Status}. Reintente o resuelva el trabajo padre para continuar.";
                            var blockerChanged = item.WaitingForExecutionQueueItemId != incompleteParent.Id
                                                 || !string.Equals(item.WaitingForResource, "trabajo padre", StringComparison.Ordinal)
                                                 || !string.Equals(item.WaitingReasonCode, ExecutionQueueWaitingReasonCodes.ParentExecutionPending, StringComparison.Ordinal)
                                                 || !string.Equals(item.ProgressMessage, waitingMessage, StringComparison.Ordinal);
                            if (blockerChanged)
                            {
                                item.WaitingForExecutionQueueItemId = incompleteParent.Id;
                                item.WaitingForResource = "trabajo padre";
                                item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ParentExecutionPending;
                                item.ProgressMessage = waitingMessage;
                                item.LastProgressAt = claimNow;
                                await AddLogAsync(
                                    item.Id,
                                    "Information",
                                    waitingMessage,
                                    JsonSerializer.Serialize(new
                                    {
                                        trabajoPadreId = incompleteParent.Id,
                                        estadoPadre = incompleteParent.Status,
                                        motivo = ExecutionQueueWaitingReasonCodes.ParentExecutionPending
                                    }),
                                    ct);
                                waitingStateChanged = true;
                            }
                            continue;
                        }
                        var identityDependency = await WaitForOriginIdentityResolutionsAsync(item, claimNow, ct);
                        waitingStateChanged |= identityDependency.Changed;
                        if (identityDependency.Blocked) continue;
                        var synchronizationDependency = await WaitForOriginSynchronizationsAsync(item, claimNow, ct);
                        waitingStateChanged |= synchronizationDependency.Changed;
                        if (synchronizationDependency.Blocked) continue;
                        if (await identityFailure.FailKnownUnresolvedIdentityAsync(item, ct))
                        {
                            waitingStateChanged = true;
                            await UpdateAccessChangeSnapshotAsync(item.Id, SnapshotStatusForQueueStatus(item.Status), null, ct);
                            continue;
                        }
                    if (IsAccessRemediationJob(item.JobType) && item.JobType != ExecutionQueueTypes.AccessRemediationObservation)
                        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                    var resourceKeys = await ResolveResourceKeysAsync(item, ct);
                    var resourceKeysJson = JsonSerializer.Serialize(resourceKeys, ResourceKeyJsonOptions);
                    if (!string.Equals(item.ResourceKeysJson, resourceKeysJson, StringComparison.Ordinal))
                    {
                        item.ResourceKeysJson = resourceKeysJson;
                        waitingStateChanged = true;
                    }

                    var orderedBlocker = await ResolveOrderedModelBlockerAsync(item, claimNow, ct);
                    if (orderedBlocker is not null)
                    {
                        waitingStateChanged = true;
                        if (orderedBlocker.ResolvedCurrent)
                        {
                            continue;
                        }

                        var blockerChanged = item.WaitingForExecutionQueueItemId != orderedBlocker.ItemId
                                             || !string.Equals(item.WaitingForResource, orderedBlocker.ResourceDescription, StringComparison.Ordinal)
                                             || !string.Equals(item.WaitingReasonCode, orderedBlocker.ReasonCode, StringComparison.Ordinal)
                                             || !string.Equals(item.ProgressMessage, orderedBlocker.Message, StringComparison.Ordinal);
                        if (blockerChanged)
                        {
                            item.WaitingForExecutionQueueItemId = orderedBlocker.ItemId;
                            item.WaitingForResource = orderedBlocker.ResourceDescription;
                            item.WaitingReasonCode = orderedBlocker.ReasonCode;
                            item.ProgressMessage = orderedBlocker.Message;
                            item.LastProgressAt = claimNow;
                            await AddLogAsync(
                                item.Id,
                                orderedBlocker.ReasonCode == ExecutionQueueWaitingReasonCodes.StateConflict ? "Warning" : "Information",
                                orderedBlocker.Message,
                                JsonSerializer.Serialize(new
                                {
                                    trabajoBloqueadorId = orderedBlocker.ItemId,
                                    recurso = orderedBlocker.ResourceDescription,
                                    motivo = orderedBlocker.ReasonCode
                                }),
                                ct);
                        }
                        continue;
                    }

                    var resourceKeySet = resourceKeys.Select(x => NormalizeLinkKey(x.Key)).ToHashSet(StringComparer.Ordinal);
                    var isRemediation = IsAccessRemediationJob(item.JobType);
                    var isModel = GovernedExecutionQueueJobTypes.Contains(item.JobType);
                    var taskId = isRemediation ? ResolveAccessRemediationTaskId(item) : 0;
                    if (isModel || isRemediation || item.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
                        externalEffects ??= await ModelChangeAdmissionGuard.ActiveEffectsAsync(_db, ct);
                    var destination = isRemediation && taskId > 0 && item.JobType != ExecutionQueueTypes.AccessRemediationObservation
                        ? await ModelChangeAdmissionGuard.Destinations(_db, _db.AccessRemediationTasks.AsNoTracking()
                            .Where(x => x.Id == taskId)).SingleOrDefaultAsync(ct) : null;
                    var uncertain = (externalEffects ?? []).Where(x => x.Work.Status != ExecutionQueueStatuses.Running
                        && x.Work.Id != item.Id && (x.Task.Id != taskId || item.JobType != ExecutionQueueTypes.AccessRemediationObservation));
                    (ExecutionQueueItem Item, QueueResourceKey Resource)? reservation = null;
                    foreach (var running in runningReservations.Concat(uncertain.Select(x => x.Work)))
                    {
                        var effect = isModel ? externalEffects!.FirstOrDefault(x => x.Work.Id == running.Id) : null;
                        var intersects = effect is not null
                                && await ModelChangeAdmissionGuard.IntersectsModelAsync(_db, item, effect.Destination, ct)
                            || destination is { Task.IsDryRunOnly: false }
                                && !AccessRemediationExecutionPolicy.IsReadOnlyRemediation(destination.Task.RemediationType)
                                && await ModelChangeAdmissionGuard.IntersectsModelAsync(_db, running, destination, ct);
                        var resource = intersects
                            ? new QueueResourceKey("access-effect", "el destino de acceso pendiente de verificación")
                            : await FindRunningConflictAsync(item, resourceKeySet, running, reconstructed, ct);
                        if (resource is null) continue;
                        reservation = (running, resource);
                        break;
                    }
                    if (reservation is { } blocker)
                    {
                        var waitingMessage = $"En espera de otro trabajo que utiliza {blocker.Resource!.Description} ({WorkPublicReference(blocker.Item)}).";
                        var blockerChanged = item.WaitingForExecutionQueueItemId != blocker.Item.Id
                                             || !string.Equals(item.WaitingForResource, blocker.Resource.Description, StringComparison.Ordinal)
                                             || !string.Equals(item.WaitingReasonCode, ExecutionQueueWaitingReasonCodes.ResourceBusy, StringComparison.Ordinal)
                                             || !string.Equals(item.ProgressMessage, waitingMessage, StringComparison.Ordinal);
                        if (blockerChanged)
                        {
                            item.WaitingForExecutionQueueItemId = blocker.Item.Id;
                            item.WaitingForResource = blocker.Resource.Description;
                            item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ResourceBusy;
                            item.ProgressMessage = waitingMessage;
                            item.LastProgressAt = claimNow;
                            await AddLogAsync(
                                item.Id,
                                "Information",
                                waitingMessage,
                                JsonSerializer.Serialize(new
                                {
                                    trabajoBloqueadorId = blocker.Item.Id,
                                    recurso = blocker.Resource.Description
                                }),
                                ct);
                            waitingStateChanged = true;
                        }
                        continue;
                    }

                    if (item.WaitingForExecutionQueueItemId.HasValue || !string.IsNullOrWhiteSpace(item.WaitingForResource))
                    {
                        item.WaitingForExecutionQueueItemId = null;
                        item.WaitingForResource = string.Empty;
                        item.WaitingReasonCode = string.Empty;
                        item.ProgressMessage = BuildQueueFunctionalSummary(item.JobType, item.PayloadJson);
                        item.LastProgressAt = claimNow;
                        waitingStateChanged = true;
                    }

                    var queueSetting = settings.Queues.FirstOrDefault(x => string.Equals(x.QueueName, item.QueueName, StringComparison.OrdinalIgnoreCase));
                    var maxConcurrency = Math.Max(1, queueSetting?.MaxConcurrency ?? 1);
                    var runningForQueue = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                        .CountAsync(x => !x.IsDeleted && x.QueueName == item.QueueName && x.Status == ExecutionQueueStatuses.Running, ct);
                    if (runningForQueue >= maxConcurrency)
                    {
                        continue;
                    }
                    if (item.RequestSource is "SATAxis.AgileExpiration" or "SATAxis.AgileValidity")
                    {
                        try
                        {
                            if (!await new AgileExpirationService(_db).PrepareValidityClaimAsync(item, claimNow, ct))
                                continue;
                        }
                        catch (Exception error) when (error is InvalidOperationException or JsonException)
                        {
                            item.Status = ExecutionQueueStatuses.Failed;
                            item.FinishedAt = claimNow;
                            item.ErrorMessage = $"No se pudo preparar el alcance de la transición Agile. {error.Message}";
                            item.ProgressMessage = "Revise el alcance de la transición Agile antes de reintentar.";
                            item.LastProgressAt = claimNow;
                            await AddLogAsync(item.Id, "Error", item.ErrorMessage, "{}", ct);
                            waitingStateChanged = true;
                            continue;
                        }
                    }

                    var isRetry = string.Equals(item.Status, ExecutionQueueStatuses.Retry, StringComparison.OrdinalIgnoreCase);
                    item.Status = ExecutionQueueStatuses.Running;
                    item.StartedAt = claimNow;
                    item.FinishedAt = null;
                    item.LockedUntil = claimNow.Add(lockDuration <= TimeSpan.Zero ? TimeSpan.FromMinutes(settings.LockMinutes) : lockDuration);
                    item.LockedByWorkerName = normalizedWorker;
                    item.Attempts += 1;
                    item.LastHeartbeatAt = claimNow;
                    item.ProgressPercent = CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
                        ? Math.Max(item.ProgressPercent, CertificationCampaignProgressPolicy.NotStarted)
                        : Math.Max(item.ProgressPercent, 5);
                    item.ProgressMessage = isRetry && item.ProgressCurrent > 0
                        ? $"Reintento tomado por Worker desde checkpoint {item.ProgressCurrent}/{item.ProgressTotal}"
                        : isRetry
                            ? "Reintento tomado por Worker"
                            : "Trabajo tomado por Worker";
                    item.WaitingForExecutionQueueItemId = null;
                    item.WaitingForResource = string.Empty;
                    item.WaitingReasonCode = string.Empty;
                    item.ErrorMessage = string.Empty;
                    item.LastProgressAt = claimNow;
                    await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.Running, null, ct);
                    await AddLogAsync(item.Id, "Information", $"Trabajo tomado por worker {normalizedWorker} con claim transaccional compatible con reintentos SQL.", "{}", ct);
                    await _db.SaveChangesAsync(ct);
                    return ToDto(item);
                    }
                }

                if (waitingStateChanged)
                {
                    await _db.SaveChangesAsync(ct);
                }
                return null;
            },
            cancellationToken,
            IsolationLevel.ReadCommitted);
        }
        catch (DbUpdateConcurrencyException) when (ownsClaimTransaction)
        {
            // El runner ya revirtió todo el reclamo, incluidos logs y notificaciones.
            // Otro cierre o control ganó la fila. El próximo pulso relee el estado;
            // todavía no se ejecutó ningún handler ni efecto externo.
            _db.ChangeTracker.Clear();
            return null;
        }
    }

    private async Task AcquireSettingsClaimLockAsync(CancellationToken cancellationToken)
    {
        if (!await TryAcquireClaimLockAsync(cancellationToken))
            throw new InvalidOperationException("No se pudo reservar la configuración del Worker mientras se toman trabajos. Vuelva a intentar guardar el cambio.");
    }

    private async Task<bool> TryAcquireClaimLockAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_db.Database.IsSqlServer())
        {
            return true;
        }

        var result = new SqlParameter("@result", SqlDbType.Int)
        {
            Direction = ParameterDirection.Output
        };
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC {result} = sys.sp_getapplock @Resource = N'SATAxis.ExecutionQueue.Claim', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;",
            cancellationToken);
        return result.Value is int code && code >= 0;
    }

    private async Task<bool> RecoverTimedOutWorkAsync(
        WorkerRuntimeSettingsDto settings,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var running = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == ExecutionQueueStatuses.Running)
            .OrderBy(x => x.Id)
            .Take(100)
            .ToListAsync(cancellationToken);

        var workerWindow = now.AddSeconds(-Math.Max(60, settings.PollIntervalSeconds * 4));
        var activeOwners = await _db.WorkerNodes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.LastHeartbeatAt >= workerWindow
                        && x.ActiveThreads > 0
                        && x.Status == "Running")
            .Select(x => x.WorkerName)
            .ToListAsync(cancellationToken);
        var activeOwnerSet = activeOwners.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var heartbeatGrace = TimeSpan.FromSeconds(Math.Max(60, Math.Min(300, settings.LockMinutes * 30)));

        var changed = false;
        foreach (var item in running)
        {
            var queueSetting = settings.Queues.FirstOrDefault(x => string.Equals(x.QueueName, item.QueueName, StringComparison.OrdinalIgnoreCase));
            var timeoutMinutes = Math.Max(1, queueSetting?.TimeoutMinutes ?? DefaultTimeoutMinutes(item.QueueName));
            var lockExpired = !item.LockedUntil.HasValue || item.LockedUntil.Value <= now;
            var heartbeatExpired = !item.LastHeartbeatAt.HasValue || item.LastHeartbeatAt.Value <= now.Subtract(heartbeatGrace);
            var ownerStillProcessing = !string.IsNullOrWhiteSpace(item.LockedByWorkerName) && activeOwnerSet.Contains(item.LockedByWorkerName);
            var lastActivityAt = new[] { item.StartedAt, item.LastProgressAt, item.LastHeartbeatAt }
                .Where(value => value.HasValue)
                .Select(value => value!.Value)
                .DefaultIfEmpty(item.CreatedAt)
                .Max();
            var inactivityTimedOut = lastActivityAt.AddMinutes(timeoutMinutes) <= now && !ownerStillProcessing;
            var orphanedLease = lockExpired && heartbeatExpired && !ownerStillProcessing;
            if (!orphanedLease && !inactivityTimedOut)
            {
                continue;
            }

            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            item.ErrorMessage = inactivityTimedOut
                ? $"El trabajo no informó actividad durante {timeoutMinutes} minutos."
                : "El Worker propietario dejó de informar actividad y venció la reserva del trabajo.";
            item.ProgressMessage = inactivityTimedOut
                ? "Inactividad máxima superada; preparando recuperación"
                : "Reserva perdida; preparando reintento seguro";
            item.LastProgressAt = now;
            item.FinishedAt = now;

            var completionPending = ExecutionQueueCompletionCheckpoint.Contains(item.ResultJson);
            var outcome = completionPending ? null : await PreserveRemediationOutcomeDuringControlAsync(item,
                new(false, item.ResultJson), cancellationToken, leaseLost: true);
            if (completionPending)
                RecoverPendingCompletion(item, now, now.AddSeconds(queueSetting?.RetryDelaySeconds ?? DefaultRetryDelaySeconds(item.QueueName)));
            else if (outcome is not null)
            {
                ApplyRecoveredRemediationOutcome(item, outcome, now,
                    now.AddSeconds(queueSetting?.RetryDelaySeconds ?? DefaultRetryDelaySeconds(item.QueueName)));
                await TryReconcileTerminalAccessRemediationFailureAsync(item, item.ErrorMessage, cancellationToken, preserveQueueOutcome: true);
            }
            else if (item.CancelRequested)
            {
                item.Status = ExecutionQueueStatuses.Cancelled;
            }
            else if (item.PauseRequested)
            {
                item.Status = ExecutionQueueStatuses.Paused;
                item.FinishedAt = null;
                item.ProgressMessage = "Pausado por recuperación operativa";
            }
            else if (item.Attempts < item.MaxAttempts)
            {
                item.Status = ExecutionQueueStatuses.Retry;
                item.AvailableAt = now.AddSeconds(queueSetting?.RetryDelaySeconds ?? DefaultRetryDelaySeconds(item.QueueName));
                item.FinishedAt = null;
            }
            else
            {
                item.Status = ExecutionQueueStatuses.Failed;
            }

            await UpdateAccessChangeSnapshotAsync(item.Id, SnapshotStatusForQueueStatus(item.Status), null, cancellationToken);
            await AddLogAsync(
                item.Id,
                inactivityTimedOut ? "Error" : "Warning",
                inactivityTimedOut ? "El trabajo superó el tiempo máximo sin actividad configurado." : "El trabajo perdió la reserva del Worker.",
                JsonSerializer.Serialize(new { motivo = item.ErrorMessage, ultimaActividad = lastActivityAt, siguienteEstado = item.Status }),
                cancellationToken);
            changed = true;
        }

        if (changed)
        {
            return await TrySaveRecoveryChangesAsync(cancellationToken);
        }

        return true;
    }

    private async Task<bool> TrySaveRecoveryChangesAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // La recuperación es oportunista: otro Worker o un heartbeat ganó la
            // actualización. EF revierte este SaveChanges al savepoint; se descarta
            // el estado local y el próximo ciclo relee la fila autoritativa.
            _db.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<ExecutionQueueItemDto?> CompleteByInternalIdAsync(
        long id,
        CompleteExecutionQueueItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return WithRecipientNeedClosureAsync(id, ct => CompleteCoreAsync(id, null, request, ct), cancellationToken);
    }

    public async Task<ExecutionQueueItemDto?> CompleteOwnedByInternalIdAsync(
        long id,
        string workerName,
        CompleteExecutionQueueItemRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (await StoreCompletionAsync(id, Normalize(workerName), request, cancellationToken) is { } finalized)
            return finalized;
        try
        {
            return await WithRecipientNeedClosureAsync(id, ct => CompleteCoreAsync(id, Normalize(workerName), request, ct), cancellationToken);
        }
        catch (RegistrationReservationException error) when (error.SqlReturnCode == -1
            && error.Resource == "SATAxis.ExecutionQueue.ModelRegistration" && _db.Database.CurrentTransaction is null)
        {
            return await DeferCompletionAsync(id, Normalize(workerName), error, cancellationToken);
        }
    }

    private async Task<ExecutionQueueItemDto?> CompleteCoreAsync(
        long id,
        string? expectedWorkerName,
        CompleteExecutionQueueItemRequest request,
        CancellationToken cancellationToken,
        bool retryAccessRemediationConcurrency = true
    )
    {
        var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (item is null)
        {
            return null;
        }
        var isAccessRemediationExecution = item.JobType.Equals(
            ExecutionQueueTypes.AccessRemediationExecution,
            StringComparison.OrdinalIgnoreCase);
        // La recuperación publica su evidencia y su cierre en una única transacción.
        // El cierre posterior del despachador sólo relee ese resultado ya confirmado.
        if (item.JobType == ExecutionQueueTypes.AccessRemediationObservation
            && item.RequestSource is ("ExternalOutcomeRecovery" or "ManualFailureRecovery")
            && item.Status == ExecutionQueueStatuses.Completed)
            return ToDto(item);
        if (isAccessRemediationExecution
            && item.Status is (ExecutionQueueStatuses.Completed
                or ExecutionQueueStatuses.Cancelled
                or ExecutionQueueStatuses.Rejected))
        {
            return ToDto(item);
        }
        if (isAccessRemediationExecution && item.Status == ExecutionQueueStatuses.Failed)
        {
            var reconciledTerminalFailure = await TryReconcileTerminalAccessRemediationFailureAsync(
                item,
                item.ErrorMessage,
                cancellationToken);
            if (!reconciledTerminalFailure)
            {
                return ToDto(item);
            }

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return ToDto(item);
            }
            catch (DbUpdateConcurrencyException) when (retryAccessRemediationConcurrency)
            {
                _db.ChangeTracker.Clear();
                return await CompleteCoreAsync(id, expectedWorkerName, request, cancellationToken, false);
            }
        }
        if (!string.IsNullOrWhiteSpace(expectedWorkerName))
        {
            EnsureWorkerOwns(item, expectedWorkerName);
            var acknowledgesControl = !request.Success && !request.Retryable
                && request.ErrorCode == "EXECUTION_CONTROL_REQUESTED";
            if (request.ExpectedAttempt.HasValue && (item.Attempts != request.ExpectedAttempt.Value
                || ReadCompletion(item) is null && (item.CancelRequested || item.PauseRequested)
                    && !ExecutionQueueDependencyWait.IsPending(item.JobType, request.ResultJson)
                    && !acknowledgesControl
                || !item.LockedUntil.HasValue || item.LockedUntil <= DateTimeOffset.UtcNow))
                throw new ExecutionQueueLeaseLostException(item.Id, expectedWorkerName, item.LockedByWorkerName);
        }

        if (await DeferPersonDeletionAsync(item, request, cancellationToken)
            || await DeferLogicalAccountPreparationAsync(item, request, cancellationToken))
            return ToDto(item);

        var persistedOutcome = await PreserveRemediationOutcomeDuringControlAsync(item, request, cancellationToken);
        persistedOutcome ??= await PreserveCertificationOutcomeDuringControlAsync(item, request, cancellationToken);
        if (item.CancelRequested || item.PauseRequested) persistedOutcome ??= ReadCompletion(item);
        if (persistedOutcome is not null) request = persistedOutcome;
        var finishedAt = DateTimeOffset.UtcNow;
        var identityPending = isAccessRemediationExecution && !request.Success
            && request.WaitingReasonCode is ExecutionQueueWaitingReasonCodes.ExternalIdentityPending
                or ExecutionQueueWaitingReasonCodes.ExternalObservationPending;
        var technicalFailure = identityPending || HasExecutionFailure(request);
        var withdrawnPause = persistedOutcome is null && !request.Success && !item.CancelRequested && !item.PauseRequested
            && request.ErrorCode == "EXECUTION_CONTROL_REQUESTED";
        // Los hijos y sus reintentos siguen necesitando el alcance original después de finalizar el padre.
        var resultJson = PreserveWorkerCheckpointState(item.ResultJson, NormalizeJson(request.ResultJson));
        var completionError = identityPending ? request.WaitingMessage
            : technicalFailure ? ExtractFailureSummary(request) : (request.ErrorMessage ?? string.Empty);
        var completedByWorker = item.LockedByWorkerName;

        item.FinishedAt = finishedAt;
        item.LockedUntil = null;
        item.LockedByWorkerName = string.Empty;
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingForResource = string.Empty;
        item.WaitingReasonCode = string.Empty;
        item.ResultJson = resultJson;
        item.ErrorMessage = completionError;
        item.LastProgressAt = finishedAt;

        if (item.CancelRequested && persistedOutcome is null)
        {
            item.Status = ExecutionQueueStatuses.Cancelled;
            item.ProgressMessage = "Cancelado";
            item.ProgressPercent = Math.Clamp(item.ProgressPercent, 0, 99);
            await AddLogAsync(item.Id, "Warning", "Ejecución cancelada por solicitud del usuario.", BuildPremiumLogDetails(item, "Cancelado", item.CancelReason, resultJson, completedByWorker), cancellationToken);
        }
        else if (item.PauseRequested && persistedOutcome is null)
        {
            item.Status = ExecutionQueueStatuses.Paused;
            item.FinishedAt = null;
            item.ProgressMessage = "Pausado en punto seguro";
            item.ProgressPercent = Math.Clamp(item.ProgressPercent, 0, 99);
            await AddLogAsync(item.Id, "Warning", "Ejecución pausada en punto seguro.", BuildPremiumLogDetails(item, "Pausado", item.PauseReason, resultJson, completedByWorker), cancellationToken);
        }
        else if (withdrawnPause)
        {
            // El handler ya reconoció la pausa, pero la reanudación llegó antes
            // de su cierre. Se continúa desde el checkpoint; no es un fallo técnico.
            AuthorizeAdditionalAttempt(item);
            item.Status = item.AvailableAt > finishedAt ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
            item.FinishedAt = null;
            item.ErrorMessage = string.Empty;
            item.ProgressPercent = Math.Clamp(item.ProgressPercent, 0, 99);
            item.ProgressMessage = "Pausa retirada; continuación pendiente desde el punto seguro";
        }
        else if (!technicalFailure)
        {
            item.Status = ExecutionQueueStatuses.Completed;
            item.ProgressPercent = 100;
            if (item.ProgressTotal > 0)
            {
                item.ProgressCurrent = item.ProgressTotal;
            }
            else if (!ExecutionQueueTypes.UsesPerPersonReconciliationChildren(item.JobType, item.EntityType))
            {
                item.ProgressCurrent = Math.Max(item.ProgressCurrent, 1);
                item.ProgressTotal = item.ProgressCurrent;
            }
            item.ProgressMessage = "Finalizado correctamente";
            item.LastProgressAt = finishedAt;
        }
        else
        {
            var settings = await GetSettingsAsync(cancellationToken);
            var queueSetting = settings.Queues.FirstOrDefault(x => string.Equals(x.QueueName, item.QueueName, StringComparison.OrdinalIgnoreCase));
            if (!identityPending && request.Retryable && item.Attempts < item.MaxAttempts)
            {
                item.Status = ExecutionQueueStatuses.Retry;
                item.AvailableAt = finishedAt.AddSeconds(queueSetting?.RetryDelaySeconds ?? Math.Min(1800, Math.Max(1, item.Attempts) * 120));
                item.ProgressMessage = "Error transitorio: pendiente de reintento";
            }
            else
            {
                item.Status = ExecutionQueueStatuses.Failed;
                item.ProgressMessage = !identityPending && request.Retryable
                    ? "Finalizado con error técnico después de agotar reintentos"
                    : "Finalizado con error; sin reintento automático";
            }
            if (!identityPending && request.Retryable && (request.ErrorCode == "SQL_TIMEOUT"
                || request.ErrorCode?.StartsWith("SQL_TRANSIENT_", StringComparison.Ordinal) == true))
            {
                var action = item.Status == ExecutionQueueStatuses.Retry
                    ? "Se programó otro intento. Si el error persiste, revise la disponibilidad y los bloqueos de SQL Server."
                    : "Se agotaron los intentos automáticos. Revise el diagnóstico y la evidencia antes de solicitar otro intento.";
                request = request with { UserAction = action };
                resultJson = SetSqlFailureUserAction(resultJson, request.ErrorCode, action);
                item.ResultJson = resultJson;
            }
        }

        item.LastProgressAt = DateTimeOffset.UtcNow;
        if (persistedOutcome is not null)
            await AddLogAsync(item.Id, "Warning", CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
                ? "La solicitud de control llegó después de confirmarse la certificación; se conserva el resultado."
                : "La solicitud de control llegó después de iniciar o completar la modificación externa; se conserva el resultado real.",
                item.CancelRequested ? item.CancelReason : item.PauseReason, cancellationToken);
        var success = item.Status == ExecutionQueueStatuses.Completed;
        var snapshotStatus = SnapshotStatusForQueueStatus(item.Status);
        await UpdateAccessChangeSnapshotAsync(
            item.Id,
            snapshotStatus,
            success ? finishedAt : null,
            cancellationToken);
        await AddLogAsync(
            item.Id,
            success || withdrawnPause ? "Information" : technicalFailure ? "Error" : "Warning",
            withdrawnPause ? "La pausa fue retirada antes del cierre; se conservó la continuación desde el punto seguro."
                : success
                ? "Ejecución finalizada correctamente."
                : identityPending
                    ? item.ProgressMessage
                : technicalFailure && request.Retryable && item.Status == ExecutionQueueStatuses.Retry
                    ? "Ejecución interrumpida por un error transitorio; se programó un reintento."
                    : technicalFailure && !request.Retryable
                        ? "Ejecución finalizada con un error que requiere corrección antes de reintentar."
                        : technicalFailure
                            ? "Ejecución finalizada con error técnico."
                            : "Ejecución finalizada con estado operativo no exitoso.",
            BuildPremiumLogDetails(item, success ? "Correcto" : item.Status, completionError, resultJson, completedByWorker, request),
            cancellationToken);
        var reconciledAccessRemediationFailure = await TryReconcileTerminalAccessRemediationFailureAsync(
            item,
            completionError,
            cancellationToken);
        var reconciledAccessRemediationCancellation = await TryReconcileAccessRemediationCancellationAsync(item, cancellationToken);
        await ReconcileCancelledCertificationAsync(item, cancellationToken);
        RecordProgressNotification(item);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            await CompleteCancelledReportAsync(item, cancellationToken);
            return ToDto(item);
        }
        catch (DbUpdateConcurrencyException) when ((reconciledAccessRemediationFailure || reconciledAccessRemediationCancellation) && retryAccessRemediationConcurrency)
        {
            _db.ChangeTracker.Clear();
            return await CompleteCoreAsync(id, expectedWorkerName, request, cancellationToken, false);
        }
    }

    private async Task<bool> TryReconcileTerminalAccessRemediationFailureAsync(
        ExecutionQueueItem item,
        string workerError,
        CancellationToken cancellationToken,
        bool preserveQueueOutcome = false
    )
    {
        if (item.Status != ExecutionQueueStatuses.Failed
            || !item.JobType.Equals(ExecutionQueueTypes.AccessRemediationExecution, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var taskId = ResolveAccessRemediationTaskId(item);
        if (taskId <= 0)
        {
            return false;
        }

        var hasNewerExecution = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                && x.Id > item.Id
                && x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                && x.EntityType == nameof(AccessRemediationTask)
                && x.EntityId == taskId,
                cancellationToken);
        if (hasNewerExecution)
        {
            return false;
        }

        var task = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        if (task is null || !ReconciliableAccessRemediationFailureStatuses.Contains(task.Status))
        {
            return false;
        }

        var terminalError = string.IsNullOrWhiteSpace(workerError)
            ? "El Worker finalizó la tarea de remediación con error."
            : workerError;
        var changed = task.Status != AccessRemediationStatuses.Failed
            || !string.Equals(task.ErrorMessage, terminalError, StringComparison.Ordinal);
        if ((preserveQueueOutcome || string.IsNullOrWhiteSpace(task.ResultSummary)) && !string.IsNullOrWhiteSpace(item.ResultJson))
        {
            // Un rechazo anterior a la plataforma puede salir antes de crear una ejecución
            // de remediación. Conservar su evidencia del Worker también en la tarea gobernada.
            task.ResultSummary = item.ResultJson;
            changed = true;
        }
        task.Status = AccessRemediationStatuses.Failed;
        task.ErrorMessage = terminalError;
        return changed;
    }

    public async Task<ExecutionQueueItemDto?> RetryByInternalIdAsync(
        long id,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(
            _db,
            async ct =>
            {
                var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
                if (item is null)
                {
                    return null;
                }
                await _db.Entry(item).ReloadAsync(ct);
                AccessRemediationTask? completionTask = null;
                var completion = ReadCompletion(item);
                if (item.JobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
                {
                    var completionTaskId = ResolveAccessRemediationTaskId(item);
                    completionTask = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                        .SingleOrDefaultAsync(x => x.Id == completionTaskId && !x.IsDeleted, ct);
                    if (completionTask is not null) await _db.Entry(completionTask).ReloadAsync(ct);
                    completion ??= await ReadVerifiedCompletionAsync(item, completionTask, ct);
                }
                if (completion is not null)
                    item.ResultJson = ExecutionQueueCompletionCheckpoint.Create(item.PublicId, item.JobType,
                        item.EntityType, item.EntityId, item.PayloadJson, completion).Write(item.ResultJson);
                var frozen = completion is null ? await LoadFrozenRetryEvidenceAsync(item, ct) : null;
                await RequireQueueActionAsync(item, "retry", ct, frozen?.QueueResult);

                var expirationBlock = AccessChangeTaskApplicationService.ResolveExpirationExecutionTimeBlockReason(item, DateTimeOffset.UtcNow);
                if (!string.IsNullOrWhiteSpace(expirationBlock))
                    throw new InvalidOperationException(expirationBlock);

                var resumesFromCheckpoint = item.ProgressCurrent > 0
                                            && item.ProgressTotal > 0
                                            && HasWorkerCheckpointState(item.ResultJson);

                var retryBlockReason = completion is not null ? null : AccessRemediationExecutionPolicy.GetRetryBlockReason(
                    item.JobType, item.Status, item.Attempts, item.WaitingReasonCode, frozen?.QueueResult ?? item.ResultJson, completionTask?.RemediationType);
                if (retryBlockReason is not null)
                {
                    throw new InvalidOperationException(retryBlockReason);
                }

                if (item.JobType is ExecutionQueueTypes.AccessRemediationExecution
                    or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
                {
                    var taskId = ResolveAccessRemediationTaskId(item);
                    var task = completionTask;
                    if (task is null || completion is null && task.Status is not (AccessRemediationStatuses.Failed
                        or AccessRemediationStatuses.PendingExecution or AccessRemediationStatuses.Approved))
                        throw new InvalidOperationException(AccessRemediationExecutionPolicy.TaskStateRetryBlockReason);
                    if (task.ApprovalCount < task.RequiredApprovalCount)
                        throw new InvalidOperationException("La operación todavía requiere aprobaciones.");
                    if (frozen is not null && task.EffectiveOperationHash != frozen.OperationHash)
                        throw new ResourceVersionConflictException("Cambió la declaración de idempotencia. Actualice la operación antes de reintentar.");
                    var taskEvidence = frozen?.TaskResult ?? (string.IsNullOrWhiteSpace(task.ResultSummary) ? item.ResultJson : task.ResultSummary);
                    var taskRetryBlock = completion is not null ? null : AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(task.Status, taskEvidence, task.IsDryRunOnly, task.RemediationType);
                    if (taskRetryBlock is not null) throw new InvalidOperationException(taskRetryBlock);
                    var otherExecution = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().AnyAsync(x =>
                        !x.IsDeleted && x.Id != item.Id && x.EntityId == task.Id
                        && (x.JobType == ExecutionQueueTypes.AccessRemediationExecution
                            || x.JobType == ExecutionQueueTypes.GrantPermission || x.JobType == ExecutionQueueTypes.RevokePermission
                            || x.JobType == ExecutionQueueTypes.AccessRemediationObservation)
                        && ((x.JobType != ExecutionQueueTypes.AccessRemediationObservation && x.Id > item.Id)
                            || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Paused), ct);
                    if (otherExecution)
                        throw new InvalidOperationException(AccessRemediationExecutionPolicy.HistoricalExecutionRetryBlockReason);
                    if (frozen is not null)
                    {
                        item.ResultJson = frozen.QueueResult;
                        task.ResultSummary = frozen.TaskResult;
                        await AddLogAsync(item.Id, "Warning", "Reintento autorizado por la idempotencia de la propuesta registrada; no se declaró un rollback ni se resolvió el resultado anterior.",
                            frozen.OperationHash, ct);
                        if (_audit is not null)
                            await _audit.WriteAsync("FrozenIdempotentRetryAuthorized", nameof(ExecutionQueueItem), item.PublicId,
                                newValues: new { frozen.OperationHash, externalOutcomeResolved = false }, cancellationToken: ct,
                                message: "Se autorizó el reintento manual por la idempotencia de la propuesta registrada.");
                    }
                    if (completion is null)
                    {
                        if (string.IsNullOrWhiteSpace(task.ResultSummary)) task.ResultSummary = taskEvidence;
                        var payload = JsonNode.Parse(item.PayloadJson) as JsonObject
                            ?? throw new InvalidOperationException("El trabajo no tiene un payload válido para el reintento manual.");
                        payload["manualRetry"] = true;
                        item.PayloadJson = payload.ToJsonString();
                        task.Status = AccessRemediationStatuses.PendingExecution;
                        task.ErrorMessage = string.Empty;
                    }
                }

                if (item.Status == ExecutionQueueStatuses.Failed && item.FinishedAt.HasValue)
                    item.RecoveryOfFailureEventKey = await _db.NotificationOccurrences.AsNoTracking()
                        .Where(notice => notice.ExecutionId == item.PublicId && notice.Severity == "Error"
                            && (notice.Kind == "ProcessResult" || notice.Kind == "ConnectorFailure"
                                || notice.Kind == "AccessVerificationResult" || notice.Kind == "OrganizationalEvent"))
                        .OrderBy(notice => notice.OccurredAt).ThenBy(notice => notice.Id)
                        .Select(notice => notice.EventKey).FirstOrDefaultAsync(ct) ?? item.RecoveryOfFailureEventKey;
                AuthorizeAdditionalAttempt(item);
                item.Status = ExecutionQueueStatuses.Retry;
                item.FinishedAt = null;
                item.WaitingReasonCode = string.Empty;
                item.WaitingForResource = string.Empty;
                item.WaitingForExecutionQueueItemId = null;
                item.AvailableAt = DateTimeOffset.UtcNow;
                item.LockedUntil = null;
                item.LockedByWorkerName = string.Empty;
                item.ErrorMessage = string.Empty;
                item.CancelRequested = false;
                item.CancelRequestedAt = null;
                item.CancelReason = string.Empty;
                item.PauseRequested = false;
                item.PausedAt = null;
                item.PauseReason = string.Empty;
                if (resumesFromCheckpoint)
                {
                    item.ProgressPercent = Math.Clamp(item.ProgressPercent, 0, 99);
                    item.ProgressMessage = $"Reenviado a cola desde checkpoint {item.ProgressCurrent}/{item.ProgressTotal}";
                }
                else
                {
                    item.ProgressPercent = 0;
                    item.ProgressCurrent = 0;
                    item.ProgressMessage = "Reenviado a cola";
                }
                item.LastProgressAt = DateTimeOffset.UtcNow;
                if (completion is not null) item.ProgressMessage = "Cierre pendiente reenviado; no se repetirá el ejecutor.";
                await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.Retry, null, ct);
                await AddLogAsync(item.Id, "Information", "Trabajo reenviado manualmente a cola.", item.ResultJson, ct);
                await _db.SaveChangesAsync(ct);
                return ToDto(item);
            },
            cancellationToken,
            IsolationLevel.Serializable);
    }

    public async Task<ExecutionQueueItemDto?> RetryAsync(
        Guid id,
        CancellationToken cancellationToken = default
    ) => await RetryAsync(id, null, cancellationToken);

    public Task<ExecutionQueueItemDto?> RetryAsync(Guid id, string? reason, CancellationToken cancellationToken = default)
        => ExecuteManualQueueActionAsync(id, "Retry", reason,
            (internalId, _, ct) => RetryByInternalIdAsync(internalId, ct), cancellationToken);

    public async Task<ExecutionQueueItemDto?> PauseByInternalIdAsync(
        long id,
        string reason,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (item is null)
        {
            return null;
        }
        await RequireQueueActionAsync(item, "pause", cancellationToken);

        ManualControlNoticeRequest.Add(_db, item, Guid.NewGuid(), resume: false);
        item.PauseRequested = true;
        item.PausedAt = DateTimeOffset.UtcNow;
        item.PauseReason = Normalize(reason);
        item.ProgressMessage = item.Status == ExecutionQueueStatuses.Running ? "Pausa solicitada" : "Pausado";
        item.LastProgressAt = DateTimeOffset.UtcNow;
        if (item.Status != ExecutionQueueStatuses.Running)
        {
            item.Status = ExecutionQueueStatuses.Paused;
            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.Paused, null, cancellationToken);
        }
        await AddLogAsync(item.Id, "Warning", item.Status == ExecutionQueueStatuses.Running ? "Pausa solicitada para trabajo en ejecución." : "Trabajo pausado.", item.PauseReason, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(item);
    }

    public Task<ExecutionQueueItemDto?> PauseAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    ) => ExecuteManualQueueActionAsync(id, "Pause", reason, PauseByInternalIdAsync, cancellationToken);

    public async Task<ExecutionQueueItemDto?> ResumeByInternalIdAsync(
        long id,
        string reason,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (item is null)
        {
            return null;
        }
        await RequireQueueActionAsync(item, "resume", cancellationToken);

        ManualControlNoticeRequest.Add(_db, item, Guid.NewGuid(), resume: true);
        item.PauseRequested = false;
        item.PausedAt = null;
        item.PauseReason = string.Empty;
        item.ProgressMessage = "Reanudado";
        item.WaitingForExecutionQueueItemId = null;
        item.WaitingReasonCode = string.Empty;
        item.WaitingForResource = string.Empty;
        item.LastProgressAt = DateTimeOffset.UtcNow;
        if (item.Status == ExecutionQueueStatuses.Paused)
        {
            if (item.Attempts > 0) AuthorizeAdditionalAttempt(item);
            var now = DateTimeOffset.UtcNow;
            item.Status = item.AvailableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued;
            if (item.AvailableAt < now)
                item.AvailableAt = now;
            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.PendingExecution, null, cancellationToken);
        }
        await AddLogAsync(item.Id, "Information", "Trabajo reanudado.", Normalize(reason), cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(item);
    }

    public Task<ExecutionQueueItemDto?> ResumeAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    ) => ExecuteManualQueueActionAsync(id, "Resume", reason, ResumeByInternalIdAsync, cancellationToken);

    public Task<ExecutionQueueItemDto?> CancelByInternalIdAsync(
        long id,
        string reason,
        CancellationToken cancellationToken = default
    )
        => WithRecipientNeedClosureAsync(id, ct => CancelCoreAsync(id, reason, ct), cancellationToken,
            requireTransaction: true);

    private async Task<ExecutionQueueItemDto?> CancelCoreAsync(long id, string reason, CancellationToken cancellationToken)
    {
        // La cancelación puede escribir esta misma fila. Reservarla al leer evita la
        // conversión S → X contra el UPDATE del claim y conserva el control de versión.
        var target = _db.Database.IsSqlServer()
            ? _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM sataxis.ExecutionQueueItem WITH (UPDLOCK) WHERE Id = {id}")
            : _db.ExecutionQueueItems.Where(row => row.Id == id);
        var item = await target.IgnoreQueryFilters().SingleOrDefaultAsync(row => !row.IsDeleted, cancellationToken);
        if (item is null)
        {
            return null;
        }
        if (item.Status is ExecutionQueueStatuses.Completed
            or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
        {
            if (await TryReconcileAccessRemediationCancellationAsync(item, cancellationToken))
                await _db.SaveChangesAsync(cancellationToken);
            await CompleteCancelledReportAsync(item, cancellationToken);
            return ToDto(item);
        }

        var governedCampaignExecution = string.Equals(item.EntityType, ExecutionQueueTypes.CertificationCampaign, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.JobType, CertificationCampaignQueueJobTypes.Execute, StringComparison.OrdinalIgnoreCase)
            && item.Attempts == 0 && !item.StartedAt.HasValue
            && (string.Equals(item.Status, ExecutionQueueStatuses.Queued, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Status, ExecutionQueueStatuses.Scheduled, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Status, ExecutionQueueStatuses.Retry, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Status, ExecutionQueueStatuses.Paused, StringComparison.OrdinalIgnoreCase));
        if (governedCampaignExecution)
        {
            return await CancelPendingCertificationAsync(item.Id, reason, cancellationToken);
        }

        var cancelBlockReason = AccessRemediationExecutionPolicy.GetCancelBlockReason(item.JobType, item.Status, item.Attempts, item.ResultJson);
        if (cancelBlockReason is not null)
            throw new InvalidOperationException(cancelBlockReason);
        if (item.Status != ExecutionQueueStatuses.Running)
        {
            var frontier = new long[] { item.Id };
            var seen = new HashSet<long> { item.Id };
            for (var depth = 0; frontier.Length > 0; depth++)
            {
                if (depth >= 32 || seen.Count > 512)
                    throw new InvalidOperationException("La cadena de hijos excede el límite de comprobación. No se puede cancelar sin resolver su alcance.");
                var children = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.ParentExecutionQueueItemId.HasValue
                        && frontier.Contains(x.ParentExecutionQueueItemId.Value)).ToListAsync(cancellationToken);
                if (children.Any(x => x.Status is ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Queued
                        or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused
                    || (x.Status == ExecutionQueueStatuses.Failed
                        && AccessRemediationExecutionPolicy.GetCancelBlockReason(x.JobType, x.Status, x.Attempts, x.ResultJson) is not null)))
                    throw new InvalidOperationException("El trabajo conserva hijos activos o efectos externos sin resolver. Finalice o cancele primero sus ejecuciones para conservar su evidencia.");
                frontier = children.Where(x => seen.Add(x.Id)).Select(x => x.Id).ToArray();
            }
            var taskId = ResolveAccessRemediationTaskId(item);
            if ((item.JobType is ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission) && taskId > 0)
            {
                var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
                if (task is null || task.Status is AccessRemediationStatuses.Running or AccessRemediationStatuses.VerificationPending
                    || (!task.IsDryRunOnly && task.ExecutedAt.HasValue && !task.VerifiedAt.HasValue
                        && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(task.ResultSummary))
                    || !task.IsDryRunOnly && AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(item.Attempts, task.ResultSummary))
                    throw new InvalidOperationException("La tarea gobernada tiene efectos externos sin verificar. Resuelva su estado real antes de cancelar.");
            }
        }

        await AdministrativeClosureScopeUpgrade.BeforeCancellationAsync(_db, item, cancellationToken);
        item.CancelRequested = true;
        item.CancelRequestedAt = DateTimeOffset.UtcNow;
        item.CancelReason = Normalize(reason);
        // Conservar el error, el resultado y los logs de la ejecución fallida.
        item.ProgressMessage = item.Status == ExecutionQueueStatuses.Running ? "Cancelación solicitada" : "Cancelado";
        item.LastProgressAt = DateTimeOffset.UtcNow;
        if (item.Status != ExecutionQueueStatuses.Running)
        {
            item.Status = ExecutionQueueStatuses.Cancelled;
            item.FinishedAt = DateTimeOffset.UtcNow;
            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            item.WaitingForExecutionQueueItemId = null;
            item.WaitingForResource = string.Empty;
            item.WaitingReasonCode = string.Empty;
            await AgileAssignmentRemovalReservation.ReleaseAsync(_db, item, cancellationToken);
            await UpdateAccessChangeSnapshotAsync(item.Id, AccessChangeSnapshotStatuses.Cancelled, null, cancellationToken);
            await CancelUnstartedRemediationAsync(item, reason, cancellationToken);
        }
        await AddLogAsync(item.Id, "Warning", item.Status == ExecutionQueueStatuses.Running ? "Cancelación solicitada para trabajo en ejecución." : "Trabajo cancelado.", item.CancelReason, cancellationToken);
        await TryReconcileAccessRemediationCancellationAsync(item, cancellationToken);
        await ReconcileCancelledCertificationAsync(item, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await CompleteCancelledReportAsync(item, cancellationToken);
        return ToDto(item);
    }

    public Task<ExecutionQueueItemDto?> CancelAsync(
        Guid id,
        string reason,
        CancellationToken cancellationToken = default
    ) => ExecuteManualQueueActionAsync(id, "Cancel", reason, CancelByInternalIdAsync, cancellationToken);

    private Task<ExecutionQueueItemDto?> ExecuteManualQueueActionAsync(Guid id, string action, string? reason,
        Func<long, string, CancellationToken, Task<ExecutionQueueItemDto?>> apply, CancellationToken cancellationToken)
    {
        Task<ExecutionQueueItemDto?> ExecuteAsync(CancellationToken ct) => ExecuteCoreAsync(ct);
        async Task<ExecutionQueueItemDto?> ExecuteCoreAsync(CancellationToken ct)
        {
            var internalId = await ResolveInternalIdAsync(id, ct);
            if (!internalId.HasValue) return null;
            var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var operationReason = OperationReasonRules.NormalizeAndValidate(reason, generalReasonMode) ?? string.Empty;
            var previousStatus = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.Id == internalId.Value).Select(item => item.Status).SingleAsync(ct);
            var updated = await apply(internalId.Value, operationReason, ct);
            if (updated is null) return null;
            if (_audit is not null && !(action == "Cancel" && previousStatus is
                    (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)))
                await _audit.WriteCapturedOperationReasonAsync(action switch
                    {
                        "Retry" => "ExecutionQueueManualRetried",
                        "Pause" => "ExecutionQueueManualPaused",
                        "Resume" => "ExecutionQueueManualResumed",
                        _ => "ExecutionQueueManualCancelled"
                    }, nameof(ExecutionQueueItem), id,
                    newValues: new { Status = updated.Status }, justification: operationReason,
                    required: generalReasonMode == OperationReasonMode.Required, cancellationToken: ct,
                    module: "Worker", category: "Control", message: "Se solicitó una acción manual sobre el trabajo.");
            return await GetByInternalIdAsync(internalId.Value, ct);
        }
        return _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, ExecuteAsync, cancellationToken, IsolationLevel.Serializable)
            : ExecuteAsync(cancellationToken);
    }

    public async Task<ExecutionQueueItemDto?> UpdateProgressByInternalIdAsync(
        long id,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _db.ExecutionQueueItems.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (item is null)
        {
            return null;
        }
        if (request.ProgressPercent.HasValue)
        {
            item.ProgressPercent = Math.Clamp(request.ProgressPercent.Value, 0, 100);
        }
        if (request.ProgressCurrent.HasValue)
        {
            item.ProgressCurrent = Math.Max(0, request.ProgressCurrent.Value);
        }
        if (request.ProgressTotal.HasValue)
        {
            item.ProgressTotal = Math.Max(0, request.ProgressTotal.Value);
        }
        if (!string.IsNullOrWhiteSpace(request.ProgressMessage))
        {
            item.ProgressMessage = request.ProgressMessage.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.CheckpointToken))
        {
            item.ResultJson = SetWorkerCheckpointToken(item.ResultJson, request.CheckpointToken);
        }
        item.LastProgressAt = DateTimeOffset.UtcNow;
        RecordProgressNotification(item);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(item);
    }

    public async Task<ExecutionQueueItemDto?> UpdateProgressAsync(
        Guid id,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await ResolveInternalIdAsync(id, cancellationToken);
        return internalId.HasValue ? await UpdateProgressByInternalIdAsync(internalId.Value, request, cancellationToken) : null;
    }

    public async Task<ExecutionQueueItemDto?> UpdateOwnedProgressByInternalIdAsync(
        long id,
        string workerName,
        TimeSpan lockDuration,
        UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedWorker = Normalize(workerName);
        for (var attempt = 0; ; attempt++)
        {
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
            if (item is null)
            {
                return null;
            }
            EnsureWorkerOwns(item, normalizedWorker);

            if (request.ProgressPercent.HasValue)
            {
                item.ProgressPercent = Math.Clamp(request.ProgressPercent.Value, 0, 100);
            }
            if (request.ProgressCurrent.HasValue)
            {
                item.ProgressCurrent = Math.Max(0, request.ProgressCurrent.Value);
            }
            if (request.ProgressTotal.HasValue)
            {
                item.ProgressTotal = Math.Max(0, request.ProgressTotal.Value);
            }
            if (!string.IsNullOrWhiteSpace(request.ProgressMessage))
            {
                item.ProgressMessage = request.ProgressMessage.Trim();
            }
            if (!string.IsNullOrWhiteSpace(request.CheckpointToken))
            {
                item.ResultJson = SetWorkerCheckpointToken(item.ResultJson, request.CheckpointToken);
            }
            var now = DateTimeOffset.UtcNow;
            item.LastProgressAt = now;
            if (!item.LastHeartbeatAt.HasValue || item.LastHeartbeatAt < now)
            {
                item.LastHeartbeatAt = now;
            }
            var nextLock = now.Add(lockDuration <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : lockDuration);
            if (!item.LockedUntil.HasValue || item.LockedUntil < nextLock)
            {
                item.LockedUntil = nextLock;
            }
            RecordProgressNotification(item);
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return ToDto(item);
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < 2
                                                          && ex.Entries.Any(entry => entry.Entity is ExecutionQueueItem))
            {
                // Sólo se repite la persistencia interna. El propietario y el estado
                // se vuelven a comprobar antes de guardar el checkpoint.
                _db.ChangeTracker.Clear();
            }
        }
    }

    public async Task HeartbeatByInternalIdAsync(
        long id,
        string workerName,
        TimeSpan lockDuration,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedWorker = Normalize(workerName);
        var now = DateTimeOffset.UtcNow;
        var nextLock = now.Add(lockDuration <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : lockDuration);

        // En SQL Server se renueva la reserva con un UPDATE directo y condicionado
        // por propietario/estado. No se materializa la entidad ni se mezcla el
        // heartbeat con el DbContext de la operación extensa.
        if (_db.Database.IsRelational())
        {
            var affected = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                .Where(x => x.Id == id
                            && !x.IsDeleted
                            && x.Status == ExecutionQueueStatuses.Running
                            && x.LockedByWorkerName == normalizedWorker)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.LastHeartbeatAt,
                        x => x.LastHeartbeatAt.HasValue && x.LastHeartbeatAt > now ? x.LastHeartbeatAt : now)
                    .SetProperty(x => x.LockedUntil,
                        x => x.LockedUntil.HasValue && x.LockedUntil > nextLock ? x.LockedUntil : nextLock)
                    .SetProperty(x => x.UpdatedAt, (DateTimeOffset?)now), cancellationToken);
            if (affected != 1)
            {
                throw new ExecutionQueueLeaseLostException(id, normalizedWorker);
            }
            return;
        }

        var item = await _db.ExecutionQueueItems.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, cancellationToken);
        if (item is null)
        {
            throw new ExecutionQueueLeaseLostException(id, normalizedWorker);
        }
        EnsureWorkerOwns(item, normalizedWorker);
        item.LastHeartbeatAt = now;
        item.LockedUntil = nextLock;
        item.UpdatedAt = now;
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task UpdateAccessChangeSnapshotAsync(
        long taskId,
        string status,
        DateTimeOffset? appliedAt,
        CancellationToken cancellationToken
    )
    {
        var snapshot = await _db.AccessChangeEntitySnapshots
            .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, cancellationToken);
        if (snapshot is null)
        {
            return;
        }

        snapshot.Status = status;
        // La aplicación del modelo y la reconciliación son fases distintas. Un reintento
        // de reconciliación no vuelve a habilitar la escritura de una propuesta ya aplicada.
        if (status == AccessChangeSnapshotStatuses.Applied)
            snapshot.AppliedAt ??= appliedAt;
        if (status is AccessChangeSnapshotStatuses.Cancelled or AccessChangeSnapshotStatuses.Rejected)
            TechnicalConfigurationModelCommand.DiscardProtectedCredentials(snapshot);
    }

    private static string SnapshotStatusForQueueStatus(
        string status
    )
    {
        return status switch
        {
            ExecutionQueueStatuses.Queued => AccessChangeSnapshotStatuses.PendingExecution,
            ExecutionQueueStatuses.Scheduled => AccessChangeSnapshotStatuses.Scheduled,
            ExecutionQueueStatuses.Running => AccessChangeSnapshotStatuses.Running,
            ExecutionQueueStatuses.Paused => AccessChangeSnapshotStatuses.Paused,
            ExecutionQueueStatuses.Retry => AccessChangeSnapshotStatuses.Retry,
            ExecutionQueueStatuses.Completed => AccessChangeSnapshotStatuses.Applied,
            ExecutionQueueStatuses.Failed => AccessChangeSnapshotStatuses.Failed,
            ExecutionQueueStatuses.Cancelled => AccessChangeSnapshotStatuses.Cancelled,
            ExecutionQueueStatuses.Rejected => AccessChangeSnapshotStatuses.Rejected,
            _ => status
        };
    }

    private static void EnsureWorkerOwns(
        ExecutionQueueItem item,
        string expectedWorkerName
    )
    {
        if (!string.Equals(item.Status, ExecutionQueueStatuses.Running, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(item.LockedByWorkerName, expectedWorkerName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ExecutionQueueLeaseLostException(item.Id, expectedWorkerName, item.LockedByWorkerName);
        }
    }

    private async Task<long?> ResolveCurrentSysUserIdAsync(
        CancellationToken cancellationToken
    )
    {
        if (_currentSysUser?.SysUserPublicId is not { } publicId)
        {
            return null;
        }
        return await _db.SysUsers.AsNoTracking().Where(x => x.PublicId == publicId).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private void RecordProgressNotification(ExecutionQueueItem item)
    {
        // Este registro alimenta el cursor operativo; no es un log funcional.
        // Su persistencia no depende del nivel de diagnóstico y queda en el mismo
        // SaveChanges que el progreso. El feed funcional ya excluye estos Debug.
        _db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = item.Id,
            Level = "Debug",
            Message = $"Progreso {item.ProgressPercent}% - {item.ProgressMessage}",
            DetailsJson = ProgressSnapshotJson(item)
        });
    }

    private async Task AddLogAsync(
        long itemId,
        string level,
        string message,
        string detailsJson,
        CancellationToken cancellationToken
    )
    {
        _cachedLogLevel ??= await _db.SystemParameters.AsNoTracking()
            .Where(x => x.Key == "ExecutionQueueItemLogLevel" && !x.IsDeleted)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken) ?? "Information";
        if (!ExecutionQueueLogLevelPolicy.ShouldWrite(level, _cachedLogLevel))
            return;

        _db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = itemId,
            Level = level,
            Message = message,
            DetailsJson = NormalizeJson(detailsJson)
        });
        await Task.CompletedTask;
    }

    private async Task<Dictionary<string, string>> EnsureSettingsCompatibilityAsync(
        Dictionary<string, string> map,
        CancellationToken cancellationToken
    )
    {
        var enabledQueues = ReadCsv(map, "ExecutionQueueEnabledQueues", DefaultQueues);
        var needsInitialization = ReadInt(map, QueueSettingsSchemaVersionKey, 0, 0, int.MaxValue) < CurrentQueueSettingsSchemaVersion
            || !ReadBool(map, QueueInitializationCompletedKey, false);
        if (!needsInitialization && !enabledQueues.Contains(ExecutionQueueNames.LegacyRemediation)
            && (enabledQueues.Contains(ExecutionQueueNames.Imports) || !await HasActiveTestDataJobAsync(cancellationToken)))
            return map;

        if (!_db.Database.IsRelational())
            return await EnsureSettingsCompatibilityCoreAsync(map, cancellationToken);

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            // API y Worker comparten la reserva de configuración y reclamos.
            // Releer después de esperar evita aplicar dos veces la inicialización.
            await AcquireSettingsClaimLockAsync(ct);
            var current = await ReadParametersAsync(ct);
            return await EnsureSettingsCompatibilityCoreAsync(current, ct);
        }, cancellationToken);
    }

    private Task<bool> HasActiveTestDataJobAsync(CancellationToken cancellationToken)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && (x.JobType == TestDataQueueJobTypes.Load
                               || x.JobType == TestDataQueueJobTypes.Activate
                               || x.JobType == TestDataQueueJobTypes.Deactivate
                               || x.JobType == TestDataQueueJobTypes.Remove)
                           && (x.Status == ExecutionQueueStatuses.Queued
                               || x.Status == ExecutionQueueStatuses.Scheduled
                               || x.Status == ExecutionQueueStatuses.Retry
                               || x.Status == ExecutionQueueStatuses.Paused
                               || x.Status == ExecutionQueueStatuses.Running),
                cancellationToken);

    private async Task<Dictionary<string, string>> EnsureSettingsCompatibilityCoreAsync(
        Dictionary<string, string> map,
        CancellationToken cancellationToken
    )
    {
        var currentSchemaVersion = ReadInt(map, QueueSettingsSchemaVersionKey, 0, 0, int.MaxValue);
        var queueInitializationCompleted = ReadBool(map, QueueInitializationCompletedKey, false);
        var enabledQueues = ReadCsv(map, "ExecutionQueueEnabledQueues", DefaultQueues);
        var changed = false;

        if (enabledQueues.Remove(ExecutionQueueNames.LegacyRemediation))
        {
            enabledQueues.Add(ExecutionQueueNames.PlatformRemediation);
            changed = true;
        }

        // La configuración inicial consolida el motor transaccional y el contrato versionado de colas. En una actualización,
        // cualquier cola enterprise desconocida para el esquema anterior se habilita
        // una sola vez. Luego el administrador puede deshabilitarla explícitamente.
        if (currentSchemaVersion < CurrentQueueSettingsSchemaVersion || !queueInitializationCompleted)
        {
            foreach (var queueName in ExecutionQueueNames.RequiredForEnterprise)
            {
                changed |= enabledQueues.Add(queueName);
            }

            await UpsertParameterAsync(
                QueueSettingsSchemaVersionKey,
                CurrentQueueSettingsSchemaVersion.ToString(),
                "Number",
                "Worker",
                "Versión del contrato de colas batch SATAxis.",
                cancellationToken);
            await UpsertParameterAsync(
                QueueInitializationCompletedKey,
                "true",
                "Boolean",
                "Worker",
                "Indica que la configuración inicial de colas y el motor transaccional fueron aplicados.",
                cancellationToken);
            changed = true;
        }

        var activeTestDataJobExists = !enabledQueues.Contains(ExecutionQueueNames.Imports)
            && await HasActiveTestDataJobAsync(cancellationToken);

        // Una operación ya aceptada por la API nunca puede quedar silenciosamente
        // abandonada por una configuración heredada que omitió la cola imports.
        if (activeTestDataJobExists && enabledQueues.Add(ExecutionQueueNames.Imports))
        {
            changed = true;
        }

        var legacyQueueItems = currentSchemaVersion < CurrentQueueSettingsSchemaVersion || !queueInitializationCompleted
            ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && (x.QueueName == ExecutionQueueNames.LegacyRemediation
                            || x.QueueName == ExecutionQueueNames.LegacyConnectors
                            || ((x.JobType == TestDataQueueJobTypes.Load
                                 || x.JobType == TestDataQueueJobTypes.Activate
                                 || x.JobType == TestDataQueueJobTypes.Deactivate
                                 || x.JobType == TestDataQueueJobTypes.Remove
                                 || x.JobType == ExecutionQueueTypes.ConnectorRead
                                 || x.JobType == ExecutionQueueTypes.PermissionImport)
                                && x.QueueName != ExecutionQueueNames.Imports)))
            .OrderBy(x => x.Id)
            .Take(1000)
            .ToListAsync(cancellationToken)
            : [];

        foreach (var item in legacyQueueItems)
        {
            item.QueueName = item.QueueName == ExecutionQueueNames.LegacyRemediation
                ? ExecutionQueueNames.PlatformRemediation
                : ExecutionQueueNames.Imports;
            changed = true;
        }

        if (!changed)
        {
            return map;
        }

        await UpsertParameterAsync(
            "ExecutionQueueEnabledQueues",
            string.Join(',', ExecutionQueueNames.All.Where(enabledQueues.Contains)),
            "String",
            "Worker",
            "Colas habilitadas para procesamiento batch.",
            cancellationToken);
        await IncrementSettingsVersionAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return await ReadParametersAsync(cancellationToken);
    }

    private async Task<Dictionary<string, string>> ReadParametersAsync(
        CancellationToken cancellationToken,
        bool readCommitted = false
    )
    {
        // La lectura previa a la reserva no retiene bloqueos de parámetros bajo
        // una transacción exterior Serializable: otro inicializador puede escribir.
        var query = readCommitted && _db.Database.IsSqlServer()
            ? _db.SystemParameters.FromSqlRaw("SELECT * FROM [sataxis].[SystemParameter] WITH (READCOMMITTED)")
            : _db.SystemParameters;
        var rows = await query.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Key.StartsWith("ExecutionQueue"))
            .Select(x => new { x.Key, x.Value }).ToListAsync(cancellationToken);
        return rows.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Value, StringComparer.OrdinalIgnoreCase);
    }

    private async Task UpsertParameterAsync(
        string key,
        string value,
        string valueType,
        string group,
        string description,
        CancellationToken cancellationToken
    )
    {
        var row = await _db.SystemParameters.IgnoreQueryFilters().FirstOrDefaultAsync(x => !x.IsDeleted && x.Key == key, cancellationToken);
        if (row is null)
        {
            _db.SystemParameters.Add(new SystemParameter { Key = key, Value = value, ValueType = valueType, Group = group, Description = description, IsEditable = true });
            return;
        }
        row.Value = value;
        row.ValueType = valueType;
        row.Group = group;
        row.Description = description;
        row.IsEditable = true;
    }

    private async Task IncrementSettingsVersionAsync(
        CancellationToken cancellationToken
    )
    {
        var map = await ReadParametersAsync(cancellationToken);
        var next = ReadLong(map, "ExecutionQueueSettingsVersion", 1, 1, long.MaxValue - 1) + 1;
        await UpsertParameterAsync("ExecutionQueueSettingsVersion", next.ToString(), "Number", "Worker", "Versión lógica de configuración del Worker para recarga dinámica.", cancellationToken);
    }


    private static string ResolveQueueForJobType(
        string jobType
    )
    {
        return jobType switch
    {
        CertificationCampaignQueueJobTypes.Execute => ExecutionQueueNames.Certification,
        CertificationCampaignQueueJobTypes.RemediateRun => ExecutionQueueNames.PlatformRemediation,
        ExecutionQueueTypes.CertificationCampaign => ExecutionQueueNames.Certification,
        ExecutionQueueTypes.LaborRoleAssignment or ExecutionQueueTypes.LaborRoleRemoval or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission or ExecutionQueueTypes.AccessModelPersonReconciliation or ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.AccessRemediationObservation => ExecutionQueueNames.IamAccess,
        TestDataQueueJobTypes.Load or TestDataQueueJobTypes.Activate or TestDataQueueJobTypes.Deactivate or TestDataQueueJobTypes.Remove => ExecutionQueueNames.Imports,
        ExecutionQueueTypes.PermissionImport => ExecutionQueueNames.Imports,
        ExecutionQueueTypes.ConnectorRead => ExecutionQueueNames.Imports,
        ExecutionQueueTypes.ReportGeneration => ExecutionQueueNames.Reports,
        ExecutionQueueTypes.Notification => ExecutionQueueNames.Notifications,
        ExecutionQueueTypes.ScheduledJob => ExecutionQueueNames.Scheduled,
        ExecutionQueueSystemJobTypes.QueueSmokeTest => ExecutionQueueNames.Default,
        _ => ExecutionQueueNames.Default
    };
    }

    private static int DefaultConcurrency(
        string queue
    )
    {
        return queue switch
    {
        "certification" => 2,
        "platform-remediation" => 2,
        "iam-access" => 3,
        _ => 1
    };
    }

    private static int DefaultPriority(
        string queue
    )
    {
        return queue switch
    {
        "iam-access" => 10,
        "platform-remediation" => 20,
        "certification" => 30,
        "imports" => 60,
        "report-views" => 50,
        "reports" => 70,
        "notifications" => 80,
        "scheduled" => 90,
        _ => 100
    };
    }

    private static int DefaultRetryDelaySeconds(
        string queue
    )
    {
        return queue switch
    {
        "iam-access" => 60,
        "platform-remediation" => 120,
        "certification" => 180,
        "imports" => 300,
        "reports" => 180,
        "notifications" => 60,
        _ => 120
    };
    }

    private static int DefaultTimeoutMinutes(
        string queue
    )
    {
        return queue switch
    {
        "imports" => 120,
        "certification" => 90,
        "reports" => 60,
        "platform-remediation" => 30,
        "iam-access" => 30,
        _ => 15
    };
    }


    private static bool HasExecutionFailure(
        CompleteExecutionQueueItemRequest request
    )
    {
        if (!request.Success)
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(request.ErrorMessage))
        {
            return true;
        }
        try
        {
            using var document = JsonDocument.Parse(NormalizeJson(request.ResultJson));
            return JsonIndicatesFailure(document.RootElement);
        }
        catch
        {
            return false;
        }
    }

    private static bool JsonIndicatesFailure(
        JsonElement element
    )
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var name = property.Name.ToLowerInvariant();
                    var value = property.Value;
                    if ((name is "success" or "succeeded" or "ok") && value.ValueKind == JsonValueKind.False)
                    {
                        return true;
                    }
                    if ((name is "failed" or "failures" or "errorcount" or "errorscount" or "invalidusers") && TryReadPositiveNumber(value))
                    {
                        return true;
                    }
                    if ((name is "error" or "errors" or "errormessage" or "exception" or "invaliduser" or "failedusers") && HasMeaningfulJsonValue(value))
                    {
                        return true;
                    }
                    if (JsonIndicatesFailure(value))
                    {
                        return true;
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (JsonIndicatesFailure(item))
                    {
                        return true;
                    }
                }
                break;
        }
        return false;
    }

    private static bool TryReadPositiveNumber(
        JsonElement value
    )
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out var parsedNumber) && parsedNumber > 0,
            JsonValueKind.String => long.TryParse(value.GetString(), out var parsedText) && parsedText > 0,
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.Object => HasMeaningfulJsonValue(value),
            _ => false
        };
    }

    private static bool HasMeaningfulJsonValue(
        JsonElement value
    )
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Number => value.TryGetInt64(out var parsedNumber) && parsedNumber != 0,
            JsonValueKind.True => true,
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.Object => value.EnumerateObject().Any(),
            _ => false
        };
    }

    private static string ExtractFailureSummary(
        CompleteExecutionQueueItemRequest request
    )
    {
        if (!string.IsNullOrWhiteSpace(request.ErrorMessage))
        {
            return Truncate(request.ErrorMessage.Trim(), 1000);
        }
        try
        {
            using var document = JsonDocument.Parse(NormalizeJson(request.ResultJson));
            if (TryFindFailureText(document.RootElement, out var value))
            {
                return Truncate(value, 1000);
            }
        }
        catch
        {
            // El resultado no era JSON: se informa el contenido recortado.
        }
        return Truncate(NormalizeJson(request.ResultJson), 1000);
    }

    private static bool TryFindFailureText(
        JsonElement element,
        out string value
    )
    {
        value = string.Empty;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var name = property.Name.ToLowerInvariant();
                if (name is "error" or "errors" or "errormessage" or "message" or "invaliduser" or "failedusers")
                {
                    value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : property.Value.GetRawText();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return true;
                    }
                }
                if (TryFindFailureText(property.Value, out value))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindFailureText(item, out value))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string BuildPremiumLogDetails(
        ExecutionQueueItem item,
        string result,
        string? message,
        string resultJson,
        string? workerName = null,
        CompleteExecutionQueueItemRequest? completion = null
    )
    {
        var normalizedMessage = Truncate((message ?? string.Empty).Trim(), 1200);
        var action = Truncate((completion?.UserAction ?? string.Empty).Trim(), 1200);
        var diagnosticSource = item.RequestSource == ReportViewContracts.RequestSource ? string.Empty
            : !string.IsNullOrWhiteSpace(completion?.TechnicalDetails)
            ? completion.TechnicalDetails
            : resultJson;
        var details = new ExecutionQueueLogDetailsV2(
            ExecutionQueueLogDetailsV2.CurrentSchemaVersion,
            normalizedMessage,
            new ExecutionQueueLogBusinessDataV2(
                result,
                item.Status,
                $"{Math.Clamp(item.ProgressPercent, 0, 100)}%",
                $"{item.Attempts}/{Math.Max(item.MaxAttempts, item.Attempts)}"),
            new ExecutionQueueLogTechnicalDataV2(
                completion?.ErrorCode ?? string.Empty,
                completion?.Retryable,
                item.CorrelationId,
                string.IsNullOrWhiteSpace(workerName) ? item.LockedByWorkerName : workerName,
                item.QueueName,
                item.JobType,
                item.StartedAt,
                item.FinishedAt),
            action,
            BuildStructuredLogDiagnostic(diagnosticSource, normalizedMessage, result));

        return JsonSerializer.Serialize(details);
    }

    private static ExecutionQueueLogDiagnosticV2? BuildStructuredLogDiagnostic(
        string? source,
        string fallbackMessage,
        string result
    )
    {
        var clean = source?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(clean) || clean == "{}")
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(clean);
            var structuredData = NormalizeNestedDiagnosticData(document.RootElement);
            var message = TryFindFailureText(structuredData, out var diagnosticMessage)
                ? Truncate(diagnosticMessage.Trim(), 1200)
                : DiagnosticFallbackMessage(fallbackMessage, result);
            return new ExecutionQueueLogDiagnosticV2(
                "ResultadoEstructurado",
                message,
                null,
                structuredData);
        }
        catch (JsonException)
        {
            return new ExecutionQueueLogDiagnosticV2(
                "Texto",
                DiagnosticFallbackMessage(fallbackMessage, result, clean),
                clean,
                null);
        }
    }

    private static JsonElement NormalizeNestedDiagnosticData(
        JsonElement value)
    {
        return JsonSerializer.SerializeToElement(NormalizeNestedDiagnosticNode(value, 0));
    }

    private static JsonNode? NormalizeNestedDiagnosticNode(
        JsonElement value,
        int depth)
    {
        if (depth >= 8)
        {
            return JsonNode.Parse(value.GetRawText());
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            var result = new JsonObject();
            foreach (var property in value.EnumerateObject())
            {
                result[property.Name] = NormalizeNestedDiagnosticNode(property.Value, depth + 1);
            }
            return result;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var result = new JsonArray();
            foreach (var item in value.EnumerateArray())
            {
                result.Add(NormalizeNestedDiagnosticNode(item, depth + 1));
            }
            return result;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            var clean = text.Trim();
            if (clean.StartsWith('{') || clean.StartsWith('['))
            {
                try
                {
                    using var nested = JsonDocument.Parse(clean);
                    return NormalizeNestedDiagnosticNode(nested.RootElement, depth + 1);
                }
                catch (JsonException)
                {
                    // Es texto que se parece a JSON, pero no constituye un documento completo.
                }
            }
            return JsonValue.Create(text);
        }

        return JsonNode.Parse(value.GetRawText());
    }

    private static string DiagnosticFallbackMessage(
        string fallbackMessage,
        string result,
        string? text = null)
    {
        if (!string.IsNullOrWhiteSpace(fallbackMessage))
        {
            return fallbackMessage;
        }
        if (!string.IsNullOrWhiteSpace(text))
        {
            return Truncate(text.Trim(), 1200);
        }
        return string.Equals(result, "Correcto", StringComparison.OrdinalIgnoreCase)
            ? "La ejecución finalizó y conserva un resultado técnico estructurado."
            : "La ejecución conserva un resultado técnico que requiere revisión.";
    }

    private static object SafeParseJson(
        string? value
    )
    {
        try
        {
            using var document = JsonDocument.Parse(NormalizeJson(value));
            return JsonSerializer.Deserialize<object>(document.RootElement.GetRawText()) ?? new { };
        }
        catch
        {
            return NormalizeJson(value);
        }
    }

    private static string Truncate(
        string value,
        int maxLength
    )
    {
        return value.Length <= maxLength ? value : value[..maxLength] + "…";
    }

    private static string QueueKey(
        string queue,
        string setting
    )
    {
        return $"ExecutionQueue.Queue.{queue}.{setting}";
    }
    private static string Normalize(
        string? value,
        string fallback = ""
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
    private static string NormalizeJson(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? "{}" : value.Trim();
    }
    private static string SetSqlFailureUserAction(string resultJson, string errorCode, string action)
    {
        try
        {
            if (JsonNode.Parse(resultJson) is JsonObject result && result["errorCode"] is JsonValue code
                && code.TryGetValue<string>(out var value) && value == errorCode)
            {
                result["userAction"] = action;
                return result.ToJsonString();
            }
        }
        catch (JsonException) { /* Conservar el diagnóstico original del ejecutor. */ }
        return resultJson;
    }

    private static string SetWorkerCheckpointToken(
        string? resultJson,
        string checkpointToken
    )
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(NormalizeJson(resultJson)) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        root["workerCheckpointToken"] = checkpointToken.Trim();
        return root.ToJsonString();
    }
    private static string PreserveWorkerCheckpointState(
        string? existingResultJson,
        string currentResultJson
    )
    {
        try
        {
            if (JsonNode.Parse(NormalizeJson(existingResultJson)) is not JsonObject existing)
            {
                return currentResultJson;
            }

            var current = JsonNode.Parse(NormalizeJson(currentResultJson)) as JsonObject ?? new JsonObject();
            PreserveProperty(existing, current, "workerCheckpointToken");
            PreserveProperty(existing, current, ExecutionQueueCompletionCheckpoint.ResultProperty);
            PreserveProperty(existing, current, "formalRelationshipPopulationCheckpoint");
            PreserveProperty(existing, current, ApplicationConnectorDeletionCheckpoint.ResultProperty);
            PreserveProperty(existing, current, PolicyAccessReconciliationCheckpoint.ResultProperty);
            PreserveProperty(existing, current, PolicyActivationPopulationCheckpoint.ResultProperty);
            PreserveProperty(existing, current, RecipientRetentionReviewCheckpoint.PropertyName);
            PreserveProperty(existing, current, TemporalAccessDestinationBinding.ResultProperty);
            return current.ToJsonString();
        }
        catch (JsonException)
        {
            // El resultado actual sigue siendo válido aunque el estado interno anterior no lo sea.
        }

        return currentResultJson;
    }

    private static bool HasWorkerCheckpointState(
        string? resultJson
    )
    {
        try
        {
            if (JsonNode.Parse(NormalizeJson(resultJson)) is not JsonObject root)
            {
                return false;
            }

            if (root["workerCheckpointToken"] is JsonValue tokenNode
                && tokenNode.TryGetValue<string>(out var token)
                && !string.IsNullOrWhiteSpace(token))
            {
                return true;
            }

            return root["formalRelationshipPopulationCheckpoint"] is JsonObject
                || root[ExecutionQueueCompletionCheckpoint.ResultProperty] is JsonObject
                || root[ApplicationConnectorDeletionCheckpoint.ResultProperty] is JsonObject
                || root[PolicyAccessReconciliationCheckpoint.ResultProperty] is JsonObject
                || root[PolicyActivationPopulationCheckpoint.ResultProperty] is JsonObject
                || root[RecipientRetentionReviewCheckpoint.PropertyName] is JsonObject
                || root[TemporalAccessDestinationBinding.ResultProperty] is JsonArray;
        }
        catch (JsonException)
        {
            return false;
        }
    }
    private static void PreserveProperty(
        JsonObject existing,
        JsonObject current,
        string propertyName
    )
    {
        if (existing[propertyName] is JsonNode value)
        {
            current[propertyName] = value.DeepClone();
        }
    }
    private static string ReadString(
        IReadOnlyDictionary<string, string> map,
        string key,
        string fallback
    )
    {
        return map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
    }
    private static int ReadInt(
        IReadOnlyDictionary<string, string> map,
        string key,
        int fallback,
        int min,
        int max
    )
    {
        return map.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? Math.Clamp(parsed, min, max) : fallback;
    }
    private static long ReadLong(
        IReadOnlyDictionary<string, string> map,
        string key,
        long fallback,
        long min,
        long max
    )
    {
        return map.TryGetValue(key, out var value) && long.TryParse(value, out var parsed) ? Math.Min(max, Math.Max(min, parsed)) : fallback;
    }
    private static bool ReadBool(
        IReadOnlyDictionary<string, string> map,
        string key,
        bool fallback
    )
    {
        return map.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed) ? parsed : fallback;
    }
    private static HashSet<string> ReadCsv(
        IReadOnlyDictionary<string, string> map,
        string key,
        IEnumerable<string> fallback
    )
    {
        var raw = map.TryGetValue(key, out var value) ? value : string.Empty;
        var values = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return values.Length == 0 ? new HashSet<string>(fallback, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
    }

    private static ExecutionQueueItemLogDto ToLogDto(
        ExecutionQueueItemLog log,
        ExecutionQueueItem? item
    )
    {
        return new(
        log.Id,
        item?.PublicId,
        log.Timestamp,
        log.Level,
        log.Message,
        log.DetailsJson,
        item?.QueueName ?? string.Empty,
        item?.JobType ?? string.Empty,
        item?.Status ?? string.Empty,
        item?.LockedByWorkerName ?? string.Empty,
            item?.CorrelationId ?? string.Empty);
    }

    private static string ProgressSnapshotJson(ExecutionQueueItem item)
    {
        return JsonSerializer.Serialize(new
        {
            status = item.Status,
            progressPercent = item.ProgressPercent,
            progressCurrent = item.ProgressCurrent,
            progressTotal = item.ProgressTotal,
            progressMessage = item.ProgressMessage,
            lastProgressAt = item.LastProgressAt
        });
    }

    private static ExecutionQueueProgressUpdateDto? ToProgressUpdate(
        ExecutionQueueItemLog log,
        ExecutionQueueItem? item)
    {
        if (item is null || !string.Equals(log.Level, "Debug", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(log.DetailsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("progressPercent", out var percent)
                || !root.TryGetProperty("progressCurrent", out var current)
                || !root.TryGetProperty("progressTotal", out var total)
                || !root.TryGetProperty("progressMessage", out var message))
            {
                return null;
            }

            var status = root.TryGetProperty("status", out var statusProperty)
                ? statusProperty.GetString() ?? item.Status
                : item.Status;
            return new ExecutionQueueProgressUpdateDto(
                item.PublicId,
                root.TryGetProperty("lastProgressAt", out var progressAt)
                    && progressAt.ValueKind == JsonValueKind.String
                    && progressAt.TryGetDateTimeOffset(out var occurredAt) ? occurredAt : log.Timestamp,
                status,
                Math.Clamp(percent.GetInt32(), 0, 100),
                Math.Max(0, current.GetInt64()),
                Math.Max(0, total.GetInt64()),
                message.GetString() ?? string.Empty);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<long?> ResolveInternalIdAsync(
        Guid publicId,
        CancellationToken cancellationToken
    )
    {
        return publicId == Guid.Empty
            ? null
            : await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.PublicId == publicId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
    }

    private static WorkerNodeDto ToWorkerNodeDto(
        WorkerNode node
    )
    {
        return new(
        node.WorkerName,
        node.MachineName,
        node.ServiceVersion,
        node.Status,
        node.ConfiguredThreads,
        node.ActiveThreads,
        node.ConfigVersion,
        node.LastHeartbeatAt,
        node.StartedAt,
        node.DetailsJson);
    }

    private static WorkerControlCommandDto ToControlCommandDto(
        WorkerControlCommand command,
        IReadOnlyDictionary<long, Guid> auditUsers
    )
    {
        return new(
        command.Id,
        command.CommandType,
        command.Status,
        AuditActorPublicIdResolver.PublicId(command.CreatedBySysUserId, auditUsers),
        command.RequestedAt,
        command.AcknowledgedAt,
        command.CompletedAt,
        command.TargetWorkerName,
        command.Reason,
        command.ResultMessage,
        command.ErrorMessage,
        command.DetailsJson);
    }

    private static ExecutionQueueItemDto ToDto(
        ExecutionQueueItem item
    )
    {
        return new(
        item.Id,
        item.PublicId,
        item.QueueName,
        item.JobType,
        item.OperationType,
        item.OperationVersion,
        item.Status,
        item.Priority,
        item.PriorityWeight,
        item.PayloadJson,
        item.RequestSource,
        item.EntityType,
        item.EntityId,
        item.EntitySequence,
        item.PredecessorExecutionQueueItemId,
        item.ParentExecutionQueueItemId,
        item.CorrelationId,
        item.AvailableAt,
        item.StartedAt,
        item.FinishedAt,
        item.LockedUntil,
        item.LockedByWorkerName,
        item.Attempts,
        Math.Max(item.MaxAttempts, item.Attempts),
        item.LastHeartbeatAt,
        item.ProgressPercent,
        item.ProgressCurrent,
        item.ProgressTotal,
        item.ProgressMessage,
        item.WaitingForExecutionQueueItemId,
        item.WaitingForResource,
        item.WaitingReasonCode,
        item.LastProgressAt,
        item.PauseRequested,
        item.PausedAt,
        item.PauseReason,
        item.CancelRequested,
        item.CancelRequestedAt,
        item.CancelReason,
        item.ResultJson,
        item.ErrorMessage)
        {
            RowVersion = Convert.ToBase64String(item.RowVersion),
            RelatedTaskRetryBlockReason = IsFailedDirectScopedReconciliation(item)
                ? "La reconciliación se ejecutó directamente. Corrija la causa y vuelva a solicitarla desde su origen."
                : null,
            OperationalRecovery = item.WaitingReasonCode == OperationalRecoveryMetadata.WaitingReasonCode
                ? OperationalRecoveryMetadata.Read(item.ResultJson, item.PublicId) : null,
            ExternalOutcomeRecovery = ExternalOutcomeRecoveryMetadata.Read(item.ResultJson, item.PublicId)
        };
    }

    private async Task<QueueBlockingWork?> ResolveOrderedModelBlockerAsync(
        ExecutionQueueItem item,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        if (await ModelChangeAdmissionGuard.EarlierPublicationAsync(_db, item, cancellationToken) is { } publication)
            return new QueueBlockingWork(publication.Id, "la publicación de la Matriz de Seguridad",
                ExecutionQueueWaitingReasonCodes.PredecessorPending,
                $"En espera de la publicación anterior {WorkPublicReference(publication)}. Debe resolverse o revisarse su alcance.");

        if (!item.EntitySequence.HasValue)
        {
            return null;
        }

        var currentSnapshot = await _db.AccessChangeEntitySnapshots
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id && !x.IsDeleted, cancellationToken);
        var plannedTransitions = await AssignmentPlanTaskCancellation.ResolvePlannedTransitionOrderingBypassIdsAsync(_db, item, cancellationToken);
        if (item.PredecessorExecutionQueueItemId.HasValue
            && !plannedTransitions.Contains(item.PredecessorExecutionQueueItemId.Value))
        {
            var predecessor = await _db.ExecutionQueueItems
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == item.PredecessorExecutionQueueItemId.Value, cancellationToken);
            if (predecessor is null || predecessor.IsDeleted)
            {
                if (currentSnapshot is not null)
                {
                    currentSnapshot.Status = AccessChangeSnapshotStatuses.BlockedByStateConflict;
                }
                return new QueueBlockingWork(
                    item.PredecessorExecutionQueueItemId.Value,
                    $"la secuencia de {item.EntityType} #{item.EntityId}",
                    ExecutionQueueWaitingReasonCodes.StateConflict,
                    predecessor is null
                        ? "En espera por conflicto de estado: el cambio anterior ya no está disponible para revalidarlo."
                        : $"En espera por conflicto de estado: no puede revalidarse el cambio anterior {WorkPublicReference(predecessor)}.");
            }

            var independentReplacement = IndependentResponsibilityChange.IsIndependentReplacement(item, predecessor);
            if (!(independentReplacement && IndependentResponsibilityChange.IsWaitingBeforeExecution(predecessor))
                && !IsResolvedModelPredecessor(predecessor)
                && !OperationalRecoveryMetadata.IsRecovered(predecessor.ResultJson, predecessor.PublicId))
            {
                var message = predecessor.Status == ExecutionQueueStatuses.Failed
                    ? $"En espera: el cambio anterior {WorkPublicReference(predecessor)} falló y debe reintentarse, cancelarse o reemplazarse de forma gobernada."
                    : $"En espera del cambio anterior {WorkPublicReference(predecessor)} sobre {item.EntityType} #{item.EntityId}.";
                return new QueueBlockingWork(
                    predecessor.Id,
                    $"la secuencia de {item.EntityType} #{item.EntityId}",
                    ExecutionQueueWaitingReasonCodes.PredecessorPending,
                    message);
            }

            // El aplicador compara la definición capturada con los campos efectivos antes de combinar cambios independientes.
            var predecessorSnapshot = independentReplacement ? null : await _db.AccessChangeEntitySnapshots
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.ExecutionQueueItemId == predecessor.Id && !x.IsDeleted, cancellationToken);
            var requiresPredecessorRebase = !OperationalRecoveryMetadata.IsRecovered(predecessor.ResultJson, predecessor.PublicId)
                && currentSnapshot is not null
                && (!predecessor.FinishedAt.HasValue
                    || currentSnapshot.CreatedAt <= predecessor.FinishedAt.Value);
            if (currentSnapshot is not null
                && predecessorSnapshot is not null
                && requiresPredecessorRebase
                && string.Equals(item.JobType, predecessor.JobType, StringComparison.OrdinalIgnoreCase))
            {
                var expectedHash = predecessor.Status == ExecutionQueueStatuses.Completed
                    ? predecessorSnapshot.EffectiveSnapshotHash
                    : predecessorSnapshot.BaseSnapshotHash;
                if (!string.IsNullOrWhiteSpace(expectedHash)
                    && string.Equals(currentSnapshot.BaseSnapshotHash, expectedHash, StringComparison.Ordinal))
                {
                    if (currentSnapshot.RebasedFromExecutionQueueItemId != predecessor.Id)
                    {
                        currentSnapshot.RebasedFromExecutionQueueItemId = predecessor.Id;
                        currentSnapshot.Revision = Math.Max(1, currentSnapshot.Revision) + 1;
                    }
                    currentSnapshot.Status = SnapshotStatusForQueueStatus(item.Status);
                }
                else if (!string.IsNullOrWhiteSpace(expectedHash)
                         && string.Equals(currentSnapshot.EffectiveSnapshotHash, expectedHash, StringComparison.Ordinal))
                {
                    // La fotografía coincide, pero cada causa conserva un delta y efectos propios.
                    // El Worker debe evaluar ese alcance incluso si el predecesor fue cancelado.
                    if (currentSnapshot.RebasedFromExecutionQueueItemId != predecessor.Id)
                    {
                        currentSnapshot.RebasedFromExecutionQueueItemId = predecessor.Id;
                        currentSnapshot.Revision = Math.Max(1, currentSnapshot.Revision) + 1;
                    }
                    currentSnapshot.Status = SnapshotStatusForQueueStatus(item.Status);
                }
                else if (!string.IsNullOrWhiteSpace(expectedHash))
                {
                    currentSnapshot.Status = AccessChangeSnapshotStatuses.BlockedByStateConflict;
                    return new QueueBlockingWork(
                        predecessor.Id,
                        $"la secuencia de {item.EntityType} #{item.EntityId}",
                        ExecutionQueueWaitingReasonCodes.StateConflict,
                        $"En espera por conflicto de estado: la base aprobada no coincide con el resultado efectivo del cambio {WorkPublicReference(predecessor)}.");
                }
            }
        }

        var currentResources = await _db.ExecutionQueueItemResources
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ExecutionQueueItemId == item.Id)
            .ToListAsync(cancellationToken);
        currentResources = currentResources
            .Where(resource => !IsObsoletePopulationPersonResource(item, resource.ResourceKey))
            .ToList();
        if (currentResources.Count == 0)
        {
            return null;
        }

        var resourceKeys = currentResources.Select(x => x.ResourceKey).Distinct().ToArray();
        var currentSequences = currentResources.ToDictionary(x => x.ResourceKey, x => x.ResourceSequence, StringComparer.Ordinal);
        var earlierResources = await _db.ExecutionQueueItemResources
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && resourceKeys.Contains(x.ResourceKey) && x.ExecutionQueueItemId != item.Id)
            .ToListAsync(cancellationToken);
        earlierResources = earlierResources
            .Where(x => currentSequences.TryGetValue(x.ResourceKey, out var sequence) && x.ResourceSequence < sequence)
            .ToList();
        if (earlierResources.Count == 0)
        {
            return null;
        }

        var earlierItemIds = earlierResources.Select(x => x.ExecutionQueueItemId).Distinct().ToArray();
        var earlierItems = await _db.ExecutionQueueItems
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => earlierItemIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var independentWaitingItems = earlierItems.Values.Where(previous =>
                IndependentResponsibilityChange.IsWaitingBeforeExecution(previous)
                && IndependentResponsibilityChange.IsIndependentReplacement(item, previous))
            .Select(previous => previous.Id).ToHashSet();
        var blockedResource = earlierResources
            .Where(x => earlierItems.TryGetValue(x.ExecutionQueueItemId, out var previous)
                        && !plannedTransitions.Contains(x.ExecutionQueueItemId)
                        && !(independentWaitingItems.Contains(x.ExecutionQueueItemId)
                            && IndependentResponsibilityChange.IsAggregateResource(item, x.ResourceKey))
                        && (previous.IsDeleted || !IsResolvedModelPredecessor(previous)))
            .OrderBy(x => x.ResourceSequence)
            .ThenBy(x => x.ExecutionQueueItemId)
            .FirstOrDefault();
        if (blockedResource is null)
        {
            return null;
        }

        var blockingItem = earlierItems[blockedResource.ExecutionQueueItemId];
        var description = currentResources.First(x => x.ResourceKey == blockedResource.ResourceKey).SafeDescription;
        var blockingMessage = blockingItem.Status == ExecutionQueueStatuses.Failed
            ? $"En espera: el trabajo incompatible {WorkPublicReference(blockingItem)} falló y todavía conserva el orden de {description}."
            : $"En espera del trabajo incompatible {WorkPublicReference(blockingItem)} que debe usar primero {description}.";
        return new QueueBlockingWork(
            blockingItem.Id,
            description,
            blockingItem.IsDeleted ? ExecutionQueueWaitingReasonCodes.StateConflict : ExecutionQueueWaitingReasonCodes.ResourceBusy,
            blockingMessage);
    }

    private static bool IsResolvedModelPredecessor(ExecutionQueueItem item)
        => item.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected
            || IsFailedDirectScopedReconciliation(item);

    private static bool IsFailedDirectScopedReconciliation(ExecutionQueueItem item)
        => item.Status == ExecutionQueueStatuses.Failed
            && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && item.RequestSource == ApplicationConnectorAccountRecipientAccessService.DirectScopedReconciliationSource;

    private static bool IsModelChangeJob(
        string jobType
    )
    {
        return jobType is ExecutionQueueTypes.LaborRoleAssignment
            or ExecutionQueueTypes.LaborRoleRemoval
            or ExecutionQueueTypes.PositionModelApplication
            or ExecutionQueueTypes.RoleModelApplication
            or ExecutionQueueTypes.LaborRoleModelApplication
            or ExecutionQueueTypes.PermissionModelApplication
            or ExecutionQueueTypes.AgileRoleModelApplication
            or ExecutionQueueTypes.AgileStructureModelApplication
            or ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
            or ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval
            or ExecutionQueueTypes.AgilePersonLifecycle
            or ExecutionQueueTypes.AccessModelReconciliation;
    }

    private async Task<IReadOnlyList<QueueResourceKey>> ResolveResourceKeysAsync(
        ExecutionQueueItem item,
        CancellationToken cancellationToken
    )
    {
        var declaredResources = await _db.ExecutionQueueItemResources
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ExecutionQueueItemId == item.Id)
            .OrderBy(x => x.ResourceKey)
            .Select(x => new QueueResourceKey(x.ResourceKey, x.SafeDescription))
            .ToListAsync(cancellationToken);
        if (item.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
            && await TryReservePersonTargetsAsync(item, declaredResources, cancellationToken))
            return declaredResources.DistinctBy(x => x.Key).OrderBy(x => x.Key, StringComparer.Ordinal).ToArray();
        var preparationPersonId = item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
            ? await ReadLogicalAccountPreparationPersonAsync(item, cancellationToken)
            : item.EntityType == nameof(Person)
                && ApplicationConnectorAccountRecipientAccessService.IsAccountCreationPlan(item.PayloadJson)
                ? item.EntityId : null;
        if (preparationPersonId.HasValue)
            declaredResources.Add(new QueueResourceKey(
                $"person-account-preparation:{CanonicalId(preparationPersonId.Value)}",
                "la preparación de Cuentas de la Identidad"));
        if (declaredResources.Count > 0 && !IsAccessRemediationJob(item.JobType))
        {
            if (ExecutionQueueTypes.UsesPerPersonReconciliationChildren(item.JobType, item.EntityType))
            {
                declaredResources = declaredResources
                    .Where(resource => !IsObsoletePopulationPersonResource(item, resource.Key))
                    .ToList();
            }
            return AddPersonReconciliationWriterResource(item, declaredResources);
        }
        if (!IsAccessRemediationJob(item.JobType))
        {
            return AddPersonReconciliationWriterResource(item, []);
        }

        var taskId = ResolveAccessRemediationTaskId(item);
        if (taskId <= 0)
        {
            return declaredResources;
        }

        var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == taskId)
            .Select(x => new
            {
                x.AccountId,
                x.AccountTechnicalConnectionId,
                x.ConnectorId,
                x.BusinessApplicationId,
                x.RemediationType,
                x.TechnicalPermissionId,
                x.TechnicalRoleId
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (task is null)
        {
            return declaredResources;
        }

        var keys = declaredResources;
        if (task.AccountId is long accountId && !task.AccountTechnicalConnectionId.HasValue)
            keys.Add(new QueueResourceKey($"account:{accountId}", $"Cuenta #{accountId}"));
        if (task.AccountTechnicalConnectionId.HasValue)
        {
            keys.Add(new QueueResourceKey($"accounttechnicalconnection:{task.AccountTechnicalConnectionId.Value}",
                $"Cuenta-Conector #{task.AccountTechnicalConnectionId.Value}"));
            keys.Add(new QueueResourceKey(
                $"account-technical-connection:{CanonicalId(task.AccountTechnicalConnectionId.Value)}",
                $"la Cuenta-Conexión Técnica #{task.AccountTechnicalConnectionId.Value}"));
        }
        else if (task.AccountId.HasValue && task.ConnectorId.HasValue)
        {
            keys.Add(new QueueResourceKey(
                $"account-technical-connection:{CanonicalId(task.AccountId.Value)}:{CanonicalId(task.ConnectorId.Value)}",
                $"la Cuenta #{task.AccountId.Value} con el Conector #{task.ConnectorId.Value}"));
        }

        var accountTechnicalConnections = new List<AccountTechnicalConnection>();
        if (task.AccountTechnicalConnectionId.HasValue)
        {
            var accountTechnicalConnection = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted && x.Id == task.AccountTechnicalConnectionId.Value, cancellationToken);
            if (accountTechnicalConnection is not null)
            {
                accountTechnicalConnections.Add(accountTechnicalConnection);
            }
        }
        else if (task.AccountId.HasValue
                 && task.BusinessApplicationId.HasValue
                 && task.RemediationType.Equals("GovernedApplicationConnectorAccountRecipientSynchronization", StringComparison.OrdinalIgnoreCase))
        {
            var identityConnectorIds = await _db.BusinessApplicationConnectors
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessApplicationId == task.BusinessApplicationId.Value)
                .Select(x => x.ConnectorId)
                .Distinct()
                .ToArrayAsync(cancellationToken);
            accountTechnicalConnections = await _db.AccountTechnicalConnections
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.AccountId == task.AccountId.Value
                            && identityConnectorIds.Contains(x.ConnectorId))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
            foreach (var accountTechnicalConnection in accountTechnicalConnections)
            {
                keys.Add(new QueueResourceKey(
                    $"account-technical-connection:{CanonicalId(accountTechnicalConnection.Id)}",
                    $"la Cuenta-Conexión Técnica #{accountTechnicalConnection.Id}"));
            }
        }

        // Las tareas antiguas pueden conservar sólo Cuenta y Conector. Resolver también
        // sus vínculos evita que otro alias de la misma identidad entre en paralelo.
        if (!task.AccountTechnicalConnectionId.HasValue && task.AccountId.HasValue && task.ConnectorId.HasValue
            && accountTechnicalConnections.Count == 0)
        {
            accountTechnicalConnections = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == task.AccountId && x.ConnectorId == task.ConnectorId)
                .ToListAsync(cancellationToken);
            foreach (var link in accountTechnicalConnections)
                keys.Add(new QueueResourceKey($"account-technical-connection:{CanonicalId(link.Id)}", $"Cuenta-Conector #{link.Id}"));
        }

        foreach (var accountTechnicalConnection in accountTechnicalConnections)
        {
            var resolvedIdentity = (accountTechnicalConnection.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified
                                       or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                                   && !string.IsNullOrWhiteSpace(accountTechnicalConnection.ExternalAccountId);
            if (resolvedIdentity)
            {
                keys.Add(PhysicalIdentity(accountTechnicalConnection));
            }
            else
            {
                keys.Add(new QueueResourceKey(
                    $"technical-connection-resolution:{CanonicalId(accountTechnicalConnection.TechnicalConnectionId)}",
                    $"la resolución de identidad de la Conexión Técnica #{accountTechnicalConnection.TechnicalConnectionId}"));
            }
        }

        var connectorId = task.ConnectorId;
        if (accountTechnicalConnections.Count == 0 && connectorId.HasValue)
        {
            keys.Add(new QueueResourceKey(
                $"connector-resolution:{CanonicalId(connectorId.Value)}",
                $"la resolución de identidad del Conector #{connectorId.Value}"));
        }

        long? technicalResourceId = null;
        if (task.TechnicalPermissionId.HasValue)
        {
            technicalResourceId = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.TechnicalPermissionId.Value)
                .Select(x => (long?)x.TechnicalAccessResourceId)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else if (task.TechnicalRoleId.HasValue)
        {
            technicalResourceId = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.TechnicalRoleId.Value)
                .Select(x => x.TechnicalAccessResourceId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (connectorId.HasValue && technicalResourceId.GetValueOrDefault() > 0)
        {
            keys.Add(new QueueResourceKey(
                $"technical-resource:{CanonicalId(connectorId.Value)}:{CanonicalId(technicalResourceId!.Value)}",
                $"el Recurso Técnico #{technicalResourceId.Value} del Conector #{connectorId.Value}"));
        }

        await AddPhysicalAliasesAsync(accountTechnicalConnections, keys, cancellationToken);
        return AddPersonReconciliationWriterResource(item, keys);
    }

    private static IReadOnlyList<QueueResourceKey> AddPersonReconciliationWriterResource(
        ExecutionQueueItem item,
        IEnumerable<QueueResourceKey> resources
    )
    {
        var keys = resources.ToList();
        if (string.Equals(
                item.JobType,
                ExecutionQueueTypes.AccessModelPersonReconciliation,
                StringComparison.OrdinalIgnoreCase))
        {
            keys.Add(new QueueResourceKey(
                PersonReconciliationWriterResourceKey,
                "la escritura del acceso técnico efectivo"));
        }

        return keys
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => x.First())
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsObsoletePopulationPersonResource(ExecutionQueueItem item, string resourceKey)
    {
        return ExecutionQueueTypes.UsesPerPersonReconciliationChildren(item.JobType, item.EntityType)
               && resourceKey.StartsWith("person-access:", StringComparison.Ordinal);
    }

    private static bool IsAccessRemediationJob(
        string jobType
    )
    {
        return jobType.Equals(ExecutionQueueTypes.AccessRemediationExecution, StringComparison.OrdinalIgnoreCase)
           || jobType.Equals(ExecutionQueueTypes.AccessRemediationObservation, StringComparison.OrdinalIgnoreCase)
           || jobType.Equals(ExecutionQueueTypes.GrantPermission, StringComparison.OrdinalIgnoreCase)
           || jobType.Equals(ExecutionQueueTypes.RevokePermission, StringComparison.OrdinalIgnoreCase);
    }

    private static long ResolveAccessRemediationTaskId(ExecutionQueueItem item)
        => AccessRemediationQueueReference.ResolveTaskId(item.EntityType, item.EntityId, item.PayloadJson);

    private static IReadOnlyList<QueueResourceKey> ParseResourceKeys(
        string resourceKeysJson
    )
    {
        if (string.IsNullOrWhiteSpace(resourceKeysJson))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<QueueResourceKey[]>(resourceKeysJson, ResourceKeyJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string CanonicalId(
        long value
    )
    {
        return value.ToString("D20", CultureInfo.InvariantCulture);
    }

    private static string NormalizeResourcePart(
        string? value
    )
    {
        return (value ?? string.Empty).Trim().ToUpperInvariant();
    }

    private sealed record QueueResourceKey(
        string Key,
        string Description
    );
    private sealed record QueueBlockingWork(
        long ItemId,
        string ResourceDescription,
        string ReasonCode,
        string Message,
        bool ResolvedCurrent = false
    );

    private sealed record BlockingChainResolution(
        IReadOnlyList<ExecutionQueueBlockerReferenceDto> Items,
        string Warning
    );

    private static string WorkPublicReference(ExecutionQueueItem item)
        => $"con ID público {item.PublicId:D}";
}
