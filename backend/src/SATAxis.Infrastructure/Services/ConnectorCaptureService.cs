using System.DirectoryServices.Protocols;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Implementación única de captura de evidencia de plataformas. Toda lectura
/// externa, normalización y persistencia técnica vive en Infrastructure.
/// </summary>
public sealed partial class ConnectorCaptureService : IConnectorCaptureService
{
    private const int MaximumCaptureRows = 50_000;
    private readonly SataxisDbContext _db;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly IExternalSqlReadService _externalSql;
    private readonly IExternalSqlReadService _externalOdbc;

    private IExternalSqlReadService SqlReader(Connector connector) =>
        connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc ? _externalOdbc : _externalSql;
    private readonly IConfigurationSecretProtector _secrets;
    private readonly IAuditWriter _audit;
    private readonly ILogger<ConnectorCaptureService> _logger;
    private readonly TechnicalAccessAssignmentStateService _assignmentState;
    private readonly IAccountIdentityApplicationService? _accountIdentity;
    private readonly AccessImpactService? _accessImpact;
    private readonly DbContextOptions<SataxisDbContext>? _failureContextOptions;
    private readonly IAccountPolicyService? _accountPolicies;
    private readonly AccountDiscoveryComparisonService _accountComparison;
    private readonly Sap.SapRoleClient _sapRoles;

    public ConnectorCaptureService(
        SataxisDbContext db,
        IExternalSqlReadService externalSql,
        IConfigurationSecretProtector secrets,
        IAuditWriter audit,
        ILogger<ConnectorCaptureService> logger,
        TechnicalAccessAssignmentStateService? assignmentState = null,
        IAccountIdentityApplicationService? accountIdentity = null,
        AccessImpactService? accessImpact = null,
        DbContextOptions<SataxisDbContext>? failureContextOptions = null,
        IAccountPolicyService? accountPolicies = null,
        AccountDiscoveryComparisonService? accountComparison = null,
        ExternalOperationErrorDiagnostics? externalErrors = null,
        Sap.SapRoleClient? sapRoles = null
    )
    {
        _db = db;
        _externalErrors = externalErrors;
        _externalSql = externalSql;
        _externalOdbc = new ExternalSqlReadService(true, externalErrors);
        _secrets = secrets;
        _audit = audit;
        _logger = logger;
        _assignmentState = assignmentState ?? new TechnicalAccessAssignmentStateService(db);
        _accountIdentity = accountIdentity;
        _accessImpact = accessImpact;
        _failureContextOptions = failureContextOptions;
        _accountPolicies = accountPolicies;
        _accountComparison = accountComparison ?? new AccountDiscoveryComparisonService();
        _sapRoles = sapRoles ?? new Sap.SapRoleClient();
    }

    public async Task<ConnectorTestResultDto> TestAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await _db.Connectors.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == connectorId, cancellationToken);
        if (connector is null)
        {
            return new ConnectorTestResultDto(false, "No se encontró el conector solicitado.", EmptyDetails());
        }

        var configuration = await LoadConfigurationAsync(connector, cancellationToken);
        using var errorContext = _externalErrors?.UseContext(
            new(connector.TechnicalConnection.Type, "Probar conexión", connector.Code, connector.PublicId));
        try
        {
            if (IsTestDataConnector(connector, configuration))
            {
                var accounts = connector.TechnicalConnectionId > 0
                    ? await _db.Accounts.AsNoTracking().CountAsync(x => x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId, cancellationToken)
                    : 0;
                return new ConnectorTestResultDto(true,
                    "Conector de datos de prueba disponible en modo de solo lectura.",
                    Details(connector, configuration, ("accounts", accounts), ("source", "SATAxis test dataset")));
            }

            if (IsSqlConnector(connector))
            {
                var preview = await SqlReader(connector).PreviewAsync(ToObjectDictionary(configuration), cancellationToken);
                return new ConnectorTestResultDto(true,
                    $"Conexión SQL de solo lectura verificada contra {preview.DataSource}/{preview.Database}.",
                    Details(
                        connector,
                        configuration,
                        ("dataSource", preview.DataSource),
                        ("database", preview.Database),
                        ("sampleRows", preview.SampleRows.Count),
                        ("users", preview.UserCount), ("accesses", preview.AccessCount)));
            }

            if (IsActiveDirectoryConnector(connector))
            {
                var sample = await ReadActiveDirectoryAsync(connector, configuration, 1, cancellationToken);
                return new ConnectorTestResultDto(true,
                    "Conexión LDAP/LDAPS y consulta de identidades verificada.",
                    Details(
                        connector,
                        configuration,
                        ("sampleRows", sample.Count),
                        ("server", First(configuration, "server", "ldapServer", "host") ?? string.Empty)));
            }

            if (SapRoleConnectionConfiguration.AppliesTo(connector.TechnicalConnection.Type))
            {
                var errors = SapRoleConnectionConfiguration.Validate(JsonSerializer.SerializeToElement(configuration)).ToArray();
                if (errors.Length > 0)
                    return new ConnectorTestResultDto(false, string.Join(" ", errors.Select(x => x.ErrorMessage)), Details(connector, configuration));
                var result = _sapRoles.IsInstalled
                    ? await _sapRoles.TestConnectionAsync(configuration, cancellationToken)
                    : await _sapRoles.ProbeAsync(cancellationToken);
                return new ConnectorTestResultDto(result.Success && result.ConnectionVerified, result.Message,
                    Details(connector, configuration, ("ncoLoaded", result.NcoLoaded), ("ncoVersion", result.NcoVersion),
                        ("rfcAdapterAvailable", _sapRoles.IsInstalled), ("sapConnectionVerified", result.ConnectionVerified),
                        ("sapErrorCode", result.ErrorCode), ("technicalErrorType", result.TechnicalErrorType), ("sapDiagnostic", result.Diagnostic)));
            }

            return new ConnectorTestResultDto(false,
                $"El tipo {connector.TechnicalConnection.Type} no tiene un adaptador de captura habilitado. No se simulará una ejecución vacía.",
                Details(connector, configuration));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (_externalErrors is not null)
                await _externalErrors.CaptureAsync(ex,
                    new(connector.TechnicalConnection.Type, "Probar conexión", connector.Code, connector.PublicId),
                    ExternalOperationErrorRedactor.Secrets(configuration));
            _logger.LogWarning("Falló la prueba del conector {ConnectorCode}", connector.Code);
            return new ConnectorTestResultDto(false, ExternalOperationErrorRedactor.Redact(SanitizeError(ex.Message), ExternalOperationErrorRedactor.Secrets(configuration)), Details(connector, configuration));
        }
    }

    public async Task<ConnectorPreviewResultDto> PreviewAsync(
        Guid connectorId,
        int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        limit = Math.Clamp(limit, 1, 50);
        var connector = await _db.Connectors.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == connectorId, cancellationToken);
        if (connector is null)
        {
            return new ConnectorPreviewResultDto(false, "No se encontró el conector solicitado.", 0, Array.Empty<IReadOnlyDictionary<string, string>>(), Array.Empty<string>(), EmptyDetails());
        }

        var configuration = await LoadConfigurationAsync(connector, cancellationToken);
        using var errorContext = _externalErrors?.UseContext(
            new(connector.TechnicalConnection.Type, "Consultar vista previa", connector.Code, connector.PublicId));
        try
        {
            if (IsTestDataConnector(connector, configuration))
            {
                var query = _db.Accounts.AsNoTracking().Where(x => connector.TechnicalConnectionId > 0 && x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId);
                var sourceRows = await query.OrderBy(x => x.Username).Take(limit)
                    .Select(x => new { x.Id, x.Username, x.Domain, x.Status, x.IsPrivileged })
                    .ToListAsync(cancellationToken);
                var sourceAccountIds = sourceRows.Select(x => x.Id).ToArray();
                var sourceApplications = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && sourceAccountIds.Contains(x.AccountTechnicalConnection.AccountId))
                    .Select(x => new
                    {
                        AccountId = x.AccountTechnicalConnection.AccountId,
                        BusinessApplicationId = x.BusinessApplicationConnector.BusinessApplicationId
                    })
                    .ToListAsync(cancellationToken);
                var applicationIdsByAccount = sourceApplications
                    .GroupBy(x => x.AccountId)
                    .ToDictionary(x => x.Key, x => string.Join(",", x.Select(link => link.BusinessApplicationId).Distinct().OrderBy(id => id)));
                var rows = sourceRows.Select(x => new Dictionary<string, string>
                {
                    ["UserName"] = x.Username,
                    ["Domain"] = x.Domain ?? string.Empty,
                    ["Status"] = x.Status,
                    ["BusinessApplicationIds"] = applicationIdsByAccount.GetValueOrDefault(x.Id, string.Empty),
                    ["Privileged"] = x.IsPrivileged.ToString()
                }).ToList();
                return new ConnectorPreviewResultDto(true, "Vista previa de la plataforma de prueba obtenida sin modificar datos.", rows.Count, rows,
                    new[] { "Inventario de cuentas leído.", "No se ejecutaron cambios sobre la plataforma." }, Details(connector, configuration));
            }

            if (IsSqlConnector(connector))
            {
                var result = await SqlReader(connector).PreviewAsync(ToObjectDictionary(configuration), cancellationToken);
                var rows = result.SampleRows.Take(limit).Select(row =>
                    (IReadOnlyDictionary<string, string>)row.ToDictionary(x => x.Key, x => Convert.ToString(x.Value) ?? string.Empty, StringComparer.OrdinalIgnoreCase)).ToList();
                return new ConnectorPreviewResultDto(true, "Vista previa SQL real obtenida en modo de solo lectura.", rows.Count, rows, result.Activity,
                    Details(connector, configuration, ("dataSource", result.DataSource), ("database", result.Database),
                        ("users", result.UserCount), ("accesses", result.AccessCount)));
            }

            if (IsActiveDirectoryConnector(connector))
            {
                var rows = await ReadActiveDirectoryAsync(connector, configuration, limit, cancellationToken);
                var preview = rows.Select(row => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["UserName"] = row.UserName,
                    ["EmployeeNumber"] = row.EmployeeNumber,
                    ["DisplayName"] = row.DisplayName,
                    ["Email"] = row.Email,
                    ["Groups"] = string.Join(", ", row.Groups.Take(8))
                }).ToList();
                return new ConnectorPreviewResultDto(true, "Vista previa LDAP/LDAPS real obtenida en modo de solo lectura.", preview.Count, preview,
                    new[] { "Conexión LDAP establecida.", "Identidades y membresías leídas sin efectuar cambios." }, Details(connector, configuration));
            }

            if (SapRoleConnectionConfiguration.AppliesTo(connector.TechnicalConnection.Type))
            {
                var result = await _sapRoles.PreviewUserRolesAsync(configuration, limit, cancellationToken);
                var rows = result.Success ? result.Accounts.Select(account =>
                    (IReadOnlyDictionary<string, string>)new Dictionary<string, string>
                    {
                        ["UserName"] = account.AccountName,
                        ["RoleCount"] = account.Roles.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["Roles"] = string.Join(", ", account.Roles.Select(role => $"{role.RoleName} [{role.ValidFrom}–{role.ValidTo}; indicador de origen: {(role.OriginFlag.Length == 0 ? "vacío" : role.OriginFlag)}]"))
                    }).ToArray() : Array.Empty<IReadOnlyDictionary<string, string>>();
                return new ConnectorPreviewResultDto(result.Success, result.Message, rows.Length, rows,
                    new[] { "Muestra acotada; no acredita inventario completo ni identidad estable.", "No se guardaron accesos observados ni se modificó SAP." },
                    Details(connector, configuration, ("sampleOnly", true), ("completeInventory", false),
                        ("sapConnectionVerified", result.ConnectionVerified), ("sapErrorCode", result.ErrorCode), ("technicalErrorType", result.TechnicalErrorType), ("sapDiagnostic", result.Diagnostic)));
            }

            return new ConnectorPreviewResultDto(false,
                $"El tipo {connector.TechnicalConnection.Type} no tiene un adaptador de captura habilitado.", 0, Array.Empty<IReadOnlyDictionary<string, string>>(),
                new[] { "La ejecución fue rechazada; SATAxis no informa falsos positivos con cero registros." }, Details(connector, configuration));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (_externalErrors is not null)
                await _externalErrors.CaptureAsync(ex,
                    new(connector.TechnicalConnection.Type, "Consultar vista previa", connector.Code, connector.PublicId),
                    ExternalOperationErrorRedactor.Secrets(configuration));
            _logger.LogWarning("Falló la vista previa del conector {ConnectorCode}", connector.Code);
            return new ConnectorPreviewResultDto(false, ExternalOperationErrorRedactor.Redact(SanitizeError(ex.Message), ExternalOperationErrorRedactor.Secrets(configuration)), 0, Array.Empty<IReadOnlyDictionary<string, string>>(), Array.Empty<string>(), Details(connector, configuration));
        }
    }

    public Task<ConnectorRunSummaryDto?> CaptureAsync(
        Guid connectorId,
        RunConnectorRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return CaptureCoreAsync(connectorId, request, null, false, cancellationToken);
    }

    private async Task<ConnectorRunSummaryDto?> CaptureCoreAsync(
        Guid connectorId,
        RunConnectorRequest request,
        IReadOnlySet<long>? scopedAccountIds,
        bool certificationCapture,
        CancellationToken cancellationToken
    )
    {
        var connector = await _db.Connectors.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == connectorId, cancellationToken);
        if (connector is null)
        {
            return null;
        }

        // La normalización y el cierre comparten observaciones persistidas. Dos
        // capturas del mismo Conector deben tener un orden único, incluso entre Workers.
        using var captureLockTiming = CertificationPerformanceSession.Measure("captura.esperabloqueoconector", connector.PublicId);
        await using var captureLock = await AcquireConnectorCaptureLockAsync(connector.Id, cancellationToken);
        captureLockTiming?.Complete();
        captureLockTiming?.Dispose();
        // Leer parámetros y registrar Running comparte la frontera del editor.
        // El lock se libera antes de consultar la plataforma; el estado Running
        // impide editar hasta que la captura termine.
        using var registrationTiming = CertificationPerformanceSession.Measure("captura.registro", connector.PublicId);
        var start = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var current = await _db.Connectors.AsNoTracking().SingleAsync(x => x.PublicId == connectorId, ct);
            var values = await LoadConfigurationAsync(current, ct);
            var registered = new ConnectorRun
            {
                ConnectorId = current.Id,
                TechnicalConnectionId = current.TechnicalConnectionId,
                TechnicalPlatformId = current.TechnicalConnection.TechnicalPlatformId,
                TechnicalConnectionType = current.TechnicalConnection.Type,
                ConnectionConfigurationFingerprint = await BuildConnectionFingerprintAsync(current.TechnicalConnectionId, ct),
                OperationalConfigurationFingerprint = Fingerprint(current.OperationalConfigurationJson),
                RunNumber = ExecutionIdentifierGenerator.CreateConnectorRunNumber(),
                Status = ConnectorRunStatuses.Running,
                DryRun = request.DryRun,
                TriggeredBy = Normalize(request.TriggeredBy, 80, "Manual"),
                StartedAt = DateTimeOffset.UtcNow,
                Summary = "Captura iniciada."
            };
            _db.ConnectorRuns.Add(registered);
            if (!certificationCapture)
                await ConnectorProcessNotice.StartRunAsync(_db, current, registered, false, ct);
            await _db.SaveChangesAsync(ct);
            return (Connector: current, Configuration: values, Run: registered);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
        registrationTiming?.Complete();
        registrationTiming?.Dispose();
        connector = start.Connector;
        var configuration = start.Configuration;
        var run = start.Run;
        using var errorContext = _externalErrors?.UseContext(
            new(connector.TechnicalConnection.Type, "Capturar evidencia externa", connector.Code,
                connector.PublicId, RunId: run.PublicId));

        using var observationTracking = certificationCapture
            ? new ConnectorObservationTrackingScope(_db, run.Id, connector.PublicId) : null;
        try
        {
            await LogAsync(run.Id, "Information", "Captura de evidencia iniciada.", new { connector.Code, connector.TechnicalConnection.Type, request.DryRun }, cancellationToken);
            using var processingTiming = CertificationPerformanceSession.Measure("captura.procesamiento", connector.PublicId);
            var result = IsTestDataConnector(connector, configuration)
                ? await CaptureInternalTestDataAsync(connector, run, configuration, scopedAccountIds, cancellationToken)
                : IsSqlConnector(connector)
                    ? await CaptureSqlAsync(connector, run, configuration, scopedAccountIds, certificationCapture, observationTracking, cancellationToken)
                    : IsActiveDirectoryConnector(connector)
                        ? await CaptureActiveDirectoryAsync(connector, run, configuration, scopedAccountIds, certificationCapture, observationTracking, cancellationToken)
                        : SapRoleConnectionConfiguration.AppliesTo(connector.TechnicalConnection.Type)
                            ? await CaptureSapRolesAsync(connector, run, configuration, scopedAccountIds, cancellationToken)
                        : throw new NotSupportedException($"No existe un adaptador productivo habilitado para el tipo {connector.TechnicalConnection.Type}.");
            processingTiming?.Complete(result.RecordsRead);
            processingTiming?.Dispose();

            using var completionTiming = CertificationPerformanceSession.Measure("captura.cierre", connector.PublicId);
            run.RecordsRead = result.RecordsRead;
            run.RecordsNormalized = result.RecordsNormalized;
            run.WarningCount = result.Warnings.Count;
            run.ErrorCount = 0;
            run.Status = result.Warnings.Count > 0 ? ConnectorRunStatuses.CompletedWithWarnings : ConnectorRunStatuses.Completed;
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.Summary = result.Message;
            foreach (var warning in result.Warnings)
            {
                _db.ConnectorSyncWarnings.Add(new ConnectorSyncWarning
                {
                    ConnectorRunId = run.Id,
                    Code = warning.Code,
                    Message = warning.Message,
                    DetailsJson = "{}"
                });
            }
            await LogAsync(run.Id, "Information", run.Summary, new { run.RecordsRead, run.RecordsNormalized, run.WarningCount }, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            await _audit.WriteAsync("ConnectorEvidenceCaptured", nameof(ConnectorRun), run.PublicId,
                newValues: new { connector.Code, run.RunNumber, run.Status, run.RecordsRead, run.RecordsNormalized },
                justification: "Captura de evidencia de plataforma para conciliación y certificación de accesos.", cancellationToken: cancellationToken);
            observationTracking?.ReleasePersisted();
            completionTiming?.Complete(result.RecordsNormalized);
            return ToSummary(run) with
            {
                IdentityCount = result.IdentityCount,
                AccountCount = result.AccountCount,
                AssignmentCount = result.AssignmentCount,
                TechnicalAccessCount = result.TechnicalAccessCount
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                await PersistCaptureCancellationAsync(run.Id);
                // Evitar que un guardado posterior restaure el estado anterior del contexto de captura.
                await _db.Entry(run).ReloadAsync(CancellationToken.None);
            }
            catch (Exception persistenceEx)
            {
                _logger.LogError(persistenceEx,
                    "No se pudo registrar la cancelación del conector {ConnectorCode}, ejecución {ConnectorRunId}",
                    connector.Code, run.Id);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (_externalErrors is not null)
                await _externalErrors.CaptureAsync(ex,
                    new(connector.TechnicalConnection.Type, "Capturar evidencia externa", connector.Code, connector.PublicId, RunId: run.PublicId),
                    ExternalOperationErrorRedactor.Secrets(configuration));
            _logger.LogError("Falló la captura del conector {ConnectorCode}, ejecución {ConnectorRunId}", connector.Code, run.Id);
            LogConcurrencyEntries(ex, connector.Code, run.Id, "captura");
            var summary = ContainsConcurrencyConflict(ex)
                ? "La captura encontró un cambio simultáneo en los datos internos. La evidencia de este Conector quedó incompleta."
                : ExternalOperationErrorRedactor.Redact(SanitizeError(ex.Message), ExternalOperationErrorRedactor.Secrets(configuration));
            try
            {
                await PersistCaptureFailureAsync(run.Id, connector.Code, connector.TechnicalConnection.Type,
                    summary, CancellationToken.None);
            }
            catch (Exception persistenceEx)
            {
                LogConcurrencyEntries(persistenceEx, connector.Code, run.Id, "registro del fallo");
                _logger.LogError(persistenceEx,
                    "No se pudo registrar el fallo del conector {ConnectorCode}, ejecución {ConnectorRunId}",
                    connector.Code, run.Id);
            }
            throw new InvalidOperationException($"Conector {connector.Code}: {summary}", ex);
        }
    }

    private async Task PersistCaptureCancellationAsync(long runId)
    {
        // La captura interrumpida puede conservar cambios parciales o versiones vencidas.
        // Su cierre usa otro contexto y no publica esos cambios pendientes.
        var options = _failureContextOptions
            ?? (DbContextOptions<SataxisDbContext>)_db.GetService<IDbContextOptions>();
        await using var db = new SataxisDbContext(options);
        var run = await db.ConnectorRuns.SingleAsync(x => x.Id == runId, CancellationToken.None);
        // La cancelación puede llegar durante la auditoría, después de confirmar el resultado.
        if (run.Status != ConnectorRunStatuses.Running) return;
        run.Status = ConnectorRunStatuses.Cancelled;
        run.FinishedAt = DateTimeOffset.UtcNow;
        run.ErrorCount = 0;
        run.Summary = "Captura de evidencia cancelada. La evidencia de esta captura quedó incompleta.";
        db.ConnectorRunLogs.Add(new ConnectorRunLog
        {
            ConnectorRunId = runId,
            Timestamp = DateTimeOffset.UtcNow,
            Level = "Information",
            Message = run.Summary,
            DetailsJson = "{}"
        });
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task PersistCaptureFailureAsync(long runId, string connectorCode, string connectionType,
        string summary, CancellationToken cancellationToken)
    {
        // El contexto de captura puede conservar una Account con RowVersion vencida.
        // Registrar el fallo en otro contexto evita volver a guardar esa Account.
        var options = _failureContextOptions;
        if (options is null && _db.Database.IsSqlServer())
        {
            options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(_db.Database.GetConnectionString()).Options;
        }
        await using var separateContext = options is null ? null : new SataxisDbContext(options);
        var db = separateContext ?? _db;
        var failedRun = await db.ConnectorRuns.SingleAsync(x => x.Id == runId, cancellationToken);
        failedRun.Status = ConnectorRunStatuses.Failed;
        failedRun.FinishedAt = DateTimeOffset.UtcNow;
        failedRun.ErrorCount = 1;
        failedRun.Summary = summary;
        db.ConnectorSyncErrors.Add(new ConnectorSyncError
        {
            ConnectorRunId = runId,
            Code = "CAPTURE_FAILED",
            Message = summary,
            DetailsJson = JsonSerializer.Serialize(new { Code = connectorCode, Type = connectionType })
        });
        db.ConnectorRunLogs.Add(new ConnectorRunLog
        {
            ConnectorRunId = runId,
            Timestamp = DateTimeOffset.UtcNow,
            Level = "Error",
            Message = "La captura de evidencia falló.",
            DetailsJson = JsonSerializer.Serialize(new { error = summary })
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    private void LogConcurrencyEntries(Exception exception, string connectorCode, long connectorRunId, string phase)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is not DbUpdateConcurrencyException concurrency) continue;
            foreach (var entry in concurrency.Entries)
            {
                var entityId = entry.Entity is BaseEntity entity ? entity.Id : 0;
                _logger.LogError(
                    "Conflicto de concurrencia durante {Phase} del Conector {ConnectorCode}, ejecución {ConnectorRunId}: entidad {EntityType}, Id {EntityId}, estado {EntityState}.",
                    phase, connectorCode, connectorRunId, entry.Metadata.ClrType.Name, entityId, entry.State);
            }
            if (concurrency.Entries.Count == 0)
            {
                _logger.LogError(
                    "Conflicto de concurrencia durante {Phase} del Conector {ConnectorCode}, ejecución {ConnectorRunId}: EF no informó entidades afectadas.",
                    phase, connectorCode, connectorRunId);
            }
        }
    }

    private static bool ContainsConcurrencyConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException) return true;
        }
        return false;
    }

    public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
        CertificationScope scope,
        CancellationToken cancellationToken = default,
        bool populationResolved = false,
        Func<int, int, CancellationToken, Task>? progressCallback = null
    )
    {
        return PrepareCertificationEvidenceCoreAsync(scope, null, populationResolved, cancellationToken, progressCallback);
    }

    public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
        CertificationScope scope,
        IReadOnlySet<Guid> connectorIds,
        CancellationToken cancellationToken = default,
        bool populationResolved = false,
        Func<int, int, CancellationToken, Task>? progressCallback = null
    )
    {
        return PrepareCertificationEvidenceCoreAsync(scope, connectorIds, populationResolved, cancellationToken, progressCallback);
    }

    private async Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceCoreAsync(
        CertificationScope scope,
        IReadOnlySet<Guid>? connectorIds,
        bool populationResolved,
        CancellationToken cancellationToken,
        Func<int, int, CancellationToken, Task>? progressCallback
    )
    {
        var capturedAt = DateTimeOffset.UtcNow;
        if (populationResolved && scope.AccountIds.Count == 0
            && scope.TechnicalPlatformIds.Count == 0 && scope.BusinessApplicationIds.Count == 0)
        {
            return new CertificationEvidencePreparationResult(true, capturedAt,
                Array.Empty<CertificationEvidenceSourceResult>(), Array.Empty<string>(),
                ["La certificación no resolvió Cuentas ni destinos técnicos para capturar evidencia."]);
        }
        var applicationsQuery = _db.BusinessApplications.AsNoTracking().Where(x => x.Status == "Active");
        if (scope.BusinessApplicationIds.Count > 0)
        {
            applicationsQuery = applicationsQuery.Where(x => scope.BusinessApplicationIds.Contains(x.Id));
        }
        if (scope.TechnicalPlatformIds.Count > 0)
        {
            applicationsQuery = applicationsQuery.Where(application =>
            ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()).Any(applicationPlatform =>
                applicationPlatform.BusinessApplicationId == application.Id
                && scope.TechnicalPlatformIds.Contains(applicationPlatform.TechnicalPlatformId)));
        }
        var applications = await applicationsQuery.ToListAsync(cancellationToken);

        var selectedApplicationIds = applications.Select(x => x.Id).ToArray();
        var technicalPlatformIds = (await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => selectedApplicationIds.Contains(x.BusinessApplicationId))
            .Select(x => x.TechnicalPlatformId)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();
        technicalPlatformIds.UnionWith(scope.TechnicalPlatformIds);
        var applicationConnectors = applications.Count == 0
            ? new List<BusinessApplicationConnector>()
            : await _db.BusinessApplicationConnectors.AsNoTracking().Where(x => applications.Select(a => a.Id).Contains(x.BusinessApplicationId)).ToListAsync(cancellationToken);
        var explicitConnectorIds = applicationConnectors.Select(x => x.ConnectorId).ToHashSet();

        var connectorsQuery = _db.Connectors.AsNoTracking()
            .Where(x => x.Status == "Active"
                && (explicitConnectorIds.Contains(x.Id)
                    || (scope.BusinessApplicationIds.Count == 0 && technicalPlatformIds.Contains(x.TechnicalConnection.TechnicalPlatformId)))
                && (scope.TechnicalPlatformIds.Count == 0 || scope.TechnicalPlatformIds.Contains(x.TechnicalConnection.TechnicalPlatformId)));
        if (connectorIds is not null)
        {
            connectorsQuery = connectorsQuery.Where(x => connectorIds.Contains(x.PublicId));
        }
        var connectors = await connectorsQuery
            .OrderBy(x => x.Code)
            .ToListAsync(cancellationToken);

        var errors = new List<string>();
        var warnings = new List<string>();
        var sources = new List<CertificationEvidenceSourceResult>();
        var missingConnectorIds = connectorIds?.Except(connectors.Select(x => x.PublicId)).ToArray() ?? [];
        var totalSources = connectors.Count + missingConnectorIds.Length;
        var processedSources = 0;
        async Task SourceCompletedAsync()
        {
            cancellationToken.ThrowIfCancellationRequested();
            processedSources++;
            if (progressCallback is not null)
                await progressCallback(processedSources, totalSources, cancellationToken);
        }
        if (progressCallback is not null) await progressCallback(0, totalSources, cancellationToken);

        if (connectorIds is not null)
        {
            foreach (var missingConnectorId in missingConnectorIds)
            {
                var message = $"El conector solicitado {missingConnectorId} ya no está activo o dejó de pertenecer al alcance.";
                errors.Add(message);
                sources.Add(new CertificationEvidenceSourceResult(
                    missingConnectorId,
                    missingConnectorId.ToString("D"),
                    "Conector no disponible",
                    "Desconocido",
                    ConnectorRunStatuses.Failed,
                    null,
                    0,
                    0,
                    1,
                    0,
                    null,
                    message));
                await SourceCompletedAsync();
            }
        }

        foreach (var application in applications)
        {
            var hasConnector = applicationConnectors.Any(x => x.BusinessApplicationId == application.Id);
            if (!hasConnector)
            {
                errors.Add($"La aplicación {application.Code} no tiene un conector de evidencia configurado.");
            }
        }

        if (applications.Count == 0 && technicalPlatformIds.Count > 0 && connectors.Count == 0)
        {
            errors.Add("El alcance seleccionado no tiene conectores activos para capturar evidencia.");
        }

        foreach (var connector in connectors)
        {
            using var sourceTiming = CertificationPerformanceSession.Measure("captura.fuente", connector.PublicId);
            var connectorStartedAt = DateTimeOffset.UtcNow;
            IReadOnlySet<long>? scopedAccountIds = null;
            var sourceFinished = false;
            try
            {
                if (populationResolved || scope.PersonIds.Count > 0 || scope.AccountIds.Count > 0)
                {
                    var accountQuery = _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                        .Where(x => !x.IsDeleted && x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId);
                    if (scope.AccountIds.Count > 0 || populationResolved)
                    {
                        accountQuery = accountQuery.Where(x => scope.AccountIds.Contains(x.Id));
                    }
                    else
                    {
                        accountQuery = accountQuery.Where(x => x.PersonId.HasValue && scope.PersonIds.Contains(x.PersonId.Value));
                    }
                    if (scope.AccountIdsByConnector is not null)
                    {
                        var connectorAccountIds = scope.AccountIdsByConnector.GetValueOrDefault(connector.Id) ?? new HashSet<long>();
                        accountQuery = accountQuery.Where(x => connectorAccountIds.Contains(x.Id));
                    }
                    scopedAccountIds = (await accountQuery.Select(x => x.Id).ToListAsync(cancellationToken)).ToHashSet();
                    if (scopedAccountIds.Count == 0)
                    {
                        var message = $"El conector {connector.Code} no tiene Cuentas objetivo dentro de esta certificación; no se realizó captura.";
                        sources.Add(new CertificationEvidenceSourceResult(
                            connector.PublicId, connector.Code, connector.Name, connector.TechnicalConnection.Type,
                            CertificationEvidenceSourceEvaluator.NoTargets, null, 0, 0, 0, 0, null, message,
                            TargetAccountCount: 0));
                        sourceFinished = true;
                        sourceTiming?.Complete();
                        continue;
                    }
                }
                var summary = await CaptureCoreAsync(connector.PublicId, new RunConnectorRequest(false, "CertificationWorker"), scopedAccountIds, true, cancellationToken)
                    ?? throw new InvalidOperationException("El conector dejó de existir durante la captura.");
                var capturedRun = await _db.ConnectorRuns.AsNoTracking()
                    .Where(x => x.PublicId == summary.RunId)
                    .Select(x => new { x.Id, x.FinishedAt })
                    .SingleAsync(cancellationToken);
                var finishedAt = capturedRun.FinishedAt;
                var captureWarnings = await _db.ConnectorSyncWarnings.AsNoTracking()
                    .Where(x => x.ConnectorRunId == capturedRun.Id)
                    .OrderBy(x => x.Id)
                    .Select(x => new { x.Code, x.Message })
                    .ToListAsync(cancellationToken);
                var warningCodes = captureWarnings.Select(x => x.Code).ToArray();
                var config = await LoadConfigurationAsync(connector, cancellationToken);
                var allowEmpty = ReadBool(config, false, "allowEmpty", "allowEmptyEvidence");
                var exhaustiveSqlQuery = IsSqlConnector(connector)
                    && !IsTestDataConnector(connector, config)
                    && ExternalSqlReadService.HasExhaustiveInventory(config);
                var sourceStatus = summary.Status;
                var sourceErrorCount = summary.ErrorCount;
                var sourceMessage = string.Join(" ", new[] { summary.Summary }
                    .Concat(captureWarnings.Select(x => x.Message)).Where(x => !string.IsNullOrWhiteSpace(x)));
                if (sourceStatus == ConnectorRunStatuses.Failed || sourceErrorCount > 0)
                {
                    errors.Add($"El conector {connector.Code} no pudo completar la captura de evidencia.");
                }
                // Una consulta SQL personalizada exitosa puede acreditar cero accesos.
                // Los demás orígenes conservan su política de plataforma vacía.
                if (summary.RecordsRead == 0 && scopedAccountIds is null
                    && sourceStatus != ConnectorRunStatuses.Failed && sourceErrorCount == 0
                    && !allowEmpty && !exhaustiveSqlQuery)
                {
                    sourceMessage = $"El conector {connector.Code} no devolvió registros en la lectura general y no admite una plataforma vacía. {sourceMessage}";
                    errors.Add(sourceMessage);
                    sourceStatus = ConnectorRunStatuses.Failed;
                    sourceErrorCount++;
                }
                else if (summary.RecordsRead == 0 && scopedAccountIds is null
                    && sourceStatus != ConnectorRunStatuses.Failed && sourceErrorCount == 0
                    && allowEmpty && !exhaustiveSqlQuery)
                {
                    warnings.Add($"El conector {connector.Code} informó una plataforma vacía y la configuración lo permite explícitamente.");
                }
                if (summary.WarningCount > 0)
                {
                    warnings.Add($"El conector {connector.Code} finalizó con {summary.WarningCount} advertencia(s).");
                }
                var absenceEvidenceComplete = CertificationEvidenceSourceEvaluator.CaptureProvesAbsence(
                    sourceStatus, sourceErrorCount, summary.WarningCount, warningCodes);
                IReadOnlyList<long>? absenceAccountIds = null;
                if (scopedAccountIds is not null)
                {
                    absenceAccountIds = CertificationEvidenceSourceEvaluator.CaptureMayProveAccountAbsence(
                            sourceStatus, sourceErrorCount, summary.WarningCount, warningCodes)
                        && (IsActiveDirectoryConnector(connector) || IsSqlConnector(connector)
                            || SapRoleConnectionConfiguration.AppliesTo(connector.TechnicalConnection.Type))
                        ? await ReadCompleteAccountIdsAsync(capturedRun.Id,
                            IsActiveDirectoryConnector(connector) ? "ActiveDirectoryInventory"
                                : IsSqlConnector(connector) ? "SqlAccessInventory" : "SapRoleInventory",
                            scopedAccountIds, cancellationToken)
                        : absenceEvidenceComplete ? scopedAccountIds.OrderBy(x => x).ToArray() : Array.Empty<long>();
                }
                sources.Add(new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name, connector.TechnicalConnection.Type,
                    sourceStatus, summary.RunId, summary.RecordsRead, summary.RecordsNormalized, sourceErrorCount, summary.WarningCount,
                    finishedAt, sourceMessage,
                    IdentityCount: summary.IdentityCount,
                    AccountCount: summary.AccountCount,
                    AssignmentCount: summary.AssignmentCount,
                    TechnicalAccessCount: summary.TechnicalAccessCount,
                    AbsenceEvidenceComplete: absenceEvidenceComplete,
                    TargetAccountCount: scopedAccountIds?.Count,
                    AbsenceAccountIds: absenceAccountIds,
                    ConfirmedAbsentAccounts: scopedAccountIds is not null && sourceErrorCount == 0
                        ? await ReadConfirmedAbsentAccountsAsync(capturedRun.Id, scopedAccountIds, cancellationToken)
                        : []));
                sourceFinished = true;
                sourceTiming?.Complete(summary.RecordsRead);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // Una captura que dejó cambios sin guardar no permite continuar con
                // otras fuentes usando el mismo contexto de la certificación.
                if (_db.ChangeTracker.HasChanges()) throw;
                var message = ExternalOperationErrorDiagnostics.TryGetCaptured(ex)?.Causes.FirstOrDefault()?.Message ?? SanitizeError(ex.Message);
                errors.Add(message);
                var failedRun = await _db.ConnectorRuns.AsNoTracking()
                    .Where(x => x.ConnectorId == connector.Id && x.Status == ConnectorRunStatuses.Failed
                                && x.StartedAt >= connectorStartedAt)
                    .OrderByDescending(x => x.StartedAt)
                    .FirstOrDefaultAsync(CancellationToken.None);
                sources.Add(new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name, connector.TechnicalConnection.Type,
                    ConnectorRunStatuses.Failed, failedRun?.PublicId, failedRun?.RecordsRead ?? 0, failedRun?.RecordsNormalized ?? 0,
                    Math.Max(1, failedRun?.ErrorCount ?? 0), failedRun?.WarningCount ?? 0, failedRun?.FinishedAt, message,
                    TargetAccountCount: scopedAccountIds?.Count));
                sourceFinished = true;
            }
            finally
            {
                if (sourceFinished) await SourceCompletedAsync();
            }
        }

        return new CertificationEvidencePreparationResult(errors.Count == 0, capturedAt, sources, errors, warnings);
    }

    private async Task<IReadOnlyList<long>> ReadCompleteAccountIdsAsync(
        long connectorRunId,
        string sourceType,
        IReadOnlySet<long> scopedAccountIds,
        CancellationToken cancellationToken)
    {
        var snapshot = await _db.ConnectorRawSnapshots.AsNoTracking()
            .Where(x => x.ConnectorRunId == connectorRunId && x.SourceType == sourceType)
            .Select(x => x.ContentJson)
            .SingleOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(snapshot))
        {
            return Array.Empty<long>();
        }
        using var document = JsonDocument.Parse(snapshot);
        if (!document.RootElement.TryGetProperty("completeAccountIds", out var ids)
            || ids.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<long>();
        }
        var completeIds = ids.EnumerateArray().Select(x => x.GetInt64()).Distinct().OrderBy(x => x).ToArray();
        return completeIds.All(scopedAccountIds.Contains) ? completeIds : Array.Empty<long>();
    }

    private async Task<IReadOnlyList<CertificationExternalAccountAbsence>> ReadConfirmedAbsentAccountsAsync(
        long connectorRunId, IReadOnlySet<long> scopedAccountIds, CancellationToken cancellationToken)
    {
        var snapshots = await _db.ConnectorRawSnapshots.AsNoTracking()
            .Where(x => x.ConnectorRunId == connectorRunId
                && (x.SourceType == "ActiveDirectoryInventory" || x.SourceType == "SqlAccessInventory"))
            .Select(x => x.ContentJson).ToListAsync(cancellationToken);
        var result = new List<CertificationExternalAccountAbsence>();
        foreach (var json in snapshots)
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("confirmedAbsentAccounts", out var value)) continue;
            var evidence = value.Deserialize<List<CertificationExternalAccountAbsence>>() ?? [];
            if (evidence.Any(x => !scopedAccountIds.Contains(x.AccountId)
                || (string.IsNullOrWhiteSpace(x.ExternalAccountId) && AccountTableAbsenceEvidence.Read(x.EvidenceJson) is null)
                || string.IsNullOrWhiteSpace(x.EvidenceJson)))
                return [];
            result.AddRange(evidence);
        }
        return result.Distinct().OrderBy(x => x.AccountId).ToArray();
    }

    private async Task<CaptureResult> CaptureInternalTestDataAsync(
        Connector connector,
        ConnectorRun run,
        IReadOnlyDictionary<string, string> configuration,
        IReadOnlySet<long>? scopedAccountIds,
        CancellationToken cancellationToken
    )
    {
        if (connector.TechnicalConnectionId <= 0)
        {
            throw new InvalidOperationException("El conector de datos de prueba no tiene Plataforma Técnica asociada.");
        }

        var accounts = await _db.Accounts.AsNoTracking()
            .Where(x => x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId
                        && x.Status == "Active"
                        && (scopedAccountIds == null || scopedAccountIds.Contains(x.Id)))
            .ToListAsync(cancellationToken);
        var accountIds = accounts.Select(x => x.Id).ToArray();
        var personIds = accounts.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).Distinct().ToArray();
        var persons = personIds.Length == 0
            ? new Dictionary<long, Person>()
            : await _db.Persons.AsNoTracking().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roleAssignments = accountIds.Length == 0 ? new List<AccountTechnicalRoleAssignment>() : await _db.AccountTechnicalRoleAssignments.AsNoTracking().Where(x => accountIds.Contains(x.AccountId) && x.ObservedState == TechnicalAccessAssignmentStates.Present).ToListAsync(cancellationToken);
        var permissionAssignments = accountIds.Length == 0 ? new List<AccountTechnicalPermissionAssignment>() : await _db.AccountTechnicalPermissionAssignments.AsNoTracking().Where(x => accountIds.Contains(x.AccountId) && x.ObservedState == TechnicalAccessAssignmentStates.Present).ToListAsync(cancellationToken);
        var roleIds = roleAssignments.Select(x => x.TechnicalRoleId).Distinct().ToArray();
        var roles = await _db.TechnicalRoles.AsNoTracking().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissionIds = permissionAssignments.Select(x => x.TechnicalPermissionId).Distinct().ToArray();
        var permissions = await _db.TechnicalPermissions.AsNoTracking().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        foreach (var person in persons.Values)
        {
            _db.DetectedIdentities.Add(new DetectedIdentity
            {
                ConnectorRunId = run.Id,
                PersonId = person.Id,
                ExternalId = person.EmployeeNumber,
                EmployeeNumber = person.EmployeeNumber,
                DisplayName = person.FullName,
                Email = person.Email,
                Status = person.EmploymentStatus,
                RawJson = JsonSerializer.Serialize(new { source = "TestData", person.EmployeeNumber })
            });
        }

        var capturedAccountIds = accounts.Select(x => x.Id).ToArray();
        var applicationConnectorAccountRecipientRows = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && capturedAccountIds.Contains(x.AccountTechnicalConnection.AccountId))
            .Select(x => new
            {
                AccountId = x.AccountTechnicalConnection.AccountId,
                BusinessApplicationId = x.BusinessApplicationConnector.BusinessApplicationId
            })
            .ToListAsync(cancellationToken);
        var applicationIdsByAccount = applicationConnectorAccountRecipientRows
            .GroupBy(x => x.AccountId)
            .ToDictionary(x => x.Key, x => x.Select(item => item.BusinessApplicationId).Distinct().OrderBy(id => id).ToArray());

        var normalizedCount = persons.Count;
        foreach (var account in accounts)
        {
            _db.DetectedAccounts.Add(new DetectedAccount
            {
                ConnectorRunId = run.Id,
                AccountId = account.Id,
                PersonId = account.PersonId,
                ExternalId = account.Username,
                Username = account.Username,
                Domain = account.Domain ?? string.Empty,
                Status = account.Status,
                IsPrivileged = account.IsPrivileged,
                LastLoginAt = account.LastLoginAt,
                RawJson = JsonSerializer.Serialize(new
                {
                    source = "TestData",
                    account.Username,
                    applicationIds = applicationIdsByAccount.GetValueOrDefault(account.Id, [])
                })
            });
            normalizedCount++;
        }

        var seenAccesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assignment in permissionAssignments)
        {
            if (!permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            var account = accounts.First(x => x.Id == assignment.AccountId);
            if (AddDetectedTechnicalAccess(run.Id, account, permission, "TestDataDirect", seenAccesses))
            {
                normalizedCount++;
            }
        }

        foreach (var assignment in roleAssignments)
        {
            if (!roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                continue;
            }
            var account = accounts.First(x => x.Id == assignment.AccountId);
            if (AddDetectedTechnicalAccess(run.Id, account, role, "TestDataRole", seenAccesses))
            {
                normalizedCount++;
            }
        }

        var raw = new
        {
            source = "SATAxis test dataset",
            connector = connector.Code,
            capturedAt = DateTimeOffset.UtcNow,
            accounts = accounts.Select(x => new { x.Id, x.Username, x.PersonId, applicationIds = applicationIdsByAccount.GetValueOrDefault(x.Id, Array.Empty<long>()), x.IsPrivileged }),
            roles = roleAssignments.Select(x => new { x.AccountId, x.TechnicalRoleId }),
            permissions = permissionAssignments.Select(x => new { x.AccountId, x.TechnicalPermissionId })
        };
        AddSnapshot(run.Id, "TestDataPlatform", raw, accounts.Count + roleAssignments.Count + permissionAssignments.Count);
        await _db.SaveChangesAsync(cancellationToken);

        return new CaptureResult(accounts.Count + roleAssignments.Count + permissionAssignments.Count, normalizedCount,
            $"Evidencia de prueba capturada: {accounts.Count} cuentas y {roleAssignments.Count + permissionAssignments.Count} asignaciones.",
            Array.Empty<CaptureWarning>(),
            AccountCount: accounts.Count,
            AssignmentCount: roleAssignments.Count + permissionAssignments.Count,
            TechnicalAccessCount: normalizedCount - accounts.Count);
    }

    private async Task<CaptureResult> CaptureSqlAsync(
        Connector connector,
        ConnectorRun run,
        IReadOnlyDictionary<string, string> configuration,
        IReadOnlySet<long>? scopedAccountIds,
        bool certificationCapture,
        ConnectorObservationTrackingScope? observationTracking,
        CancellationToken cancellationToken
    )
    {
        if (connector.TechnicalConnectionId <= 0)
        {
            throw new InvalidOperationException("El conector SQL no tiene Plataforma Técnica asociada.");
        }

        var applications = await _db.BusinessApplications.Where(application =>
            _db.BusinessApplicationConnectors.Any(link => link.BusinessApplicationId == application.Id
                && link.ConnectorId == connector.Id)).ToListAsync(cancellationToken);
        var applicationLinks = await _db.BusinessApplicationConnectors.AsNoTracking()
            .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id).ToListAsync(cancellationToken);
        var tableMechanism = ConnectorAccessMechanisms.Read(connector).SingleOrDefault(x => x.Kind == "SqlEntitlementTable");
        bool MatchesApplication(long applicationId, ExternalSqlAccessObservation observation)
        {
            if (observation.ExternalReferenceType == "SqlEntitlementTable" && tableMechanism is not null
                && !string.IsNullOrWhiteSpace(tableMechanism.ApplicationColumn))
            {
                var configured = applicationLinks.FirstOrDefault(x => x.BusinessApplicationId == applicationId)?.ExternalApplicationIdentifier;
                return !string.IsNullOrWhiteSpace(configured) && !string.IsNullOrWhiteSpace(observation.ApplicationCode)
                    && SqlTableApplicationIdentifier.Normalize(configured, tableMechanism.ApplicationIdentifierType)
                        == SqlTableApplicationIdentifier.Normalize(observation.ApplicationCode, tableMechanism.ApplicationIdentifierType);
            }
            return string.IsNullOrEmpty(observation.ApplicationCode)
                || applications.Any(x => x.Id == applicationId && x.Code == observation.ApplicationCode);
        }
        var readConfiguration = new Dictionary<string, string>(configuration, StringComparer.OrdinalIgnoreCase);
        // Requisito de cobertura derivado del catálogo, no un ámbito generado ni configuración del usuario.
        var scopeRequired = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters().AnyAsync(
            resource => !resource.IsDeleted && resource.TechnicalConnectionId == connector.TechnicalConnectionId
                && resource.ExternalReferenceType == "SqlCustomCommand" && resource.ExternalScope != null && resource.ExternalScope != "", cancellationToken);
        readConfiguration["_sataxisRequireCustomAccessScope"] = scopeRequired ? "true" : "false";
        var serializedConfiguration = JsonSerializer.Serialize(readConfiguration);
        var targetAccounts = scopedAccountIds is null
            ? null
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && scopedAccountIds.Contains(x.Id)
                            && x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId)
                .ToListAsync(cancellationToken);
        if (targetAccounts is not null && targetAccounts.Count != scopedAccountIds!.Count)
        {
            throw new InvalidOperationException("El alcance SQL contiene Cuentas que dejaron de pertenecer a la Plataforma Técnica.");
        }
        var targetExternalIdsByAccount = new Dictionary<long, string>();
        var confirmedAbsentAccounts = new List<CertificationExternalAccountAbsence>();
        var technicalIdentityFailures = new Dictionary<string, int>(StringComparer.Ordinal);
        if (targetAccounts is not null)
        {
            if (_accessImpact is null || applications.Count == 0)
                throw new InvalidOperationException("La captura SQL requiere una Aplicación asociada y resolución de identidad habilitada.");
            foreach (var target in targetAccounts)
            {
                var resolution = await CertificationPerformanceSession.MeasureAsync(
                    "captura.sql.identificacioninicial", connector.PublicId,
                    () => _accessImpact.ResolveSqlAccountForCaptureAsync(target, connector,
                        applications[0].Id, cancellationToken, confirmedAbsentAccounts));
                if (!string.IsNullOrWhiteSpace(resolution.ExternalAccountId))
                    targetExternalIdsByAccount.Add(target.Id, resolution.ExternalAccountId);
                if (resolution.ObservationStatus == AccountTechnicalConnectionResolutionStatuses.TechnicalError)
                {
                    var message = string.IsNullOrWhiteSpace(resolution.Message)
                        ? "No se pudo consultar la identidad externa."
                        : resolution.Message;
                    technicalIdentityFailures[message] = technicalIdentityFailures.GetValueOrDefault(message) + 1;
                }
            }
        }
        // Un ID que resuelve a varias Cuentas no autoriza atribuir sus accesos a ninguna.
        var ambiguousTargetIds = targetExternalIdsByAccount.GroupBy(x => x.Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).SelectMany(group => group.Select(x => x.Key)).ToArray();
        foreach (var accountId in ambiguousTargetIds) targetExternalIdsByAccount.Remove(accountId);
        var technicalFailureCount = technicalIdentityFailures.Values.Sum();
        if (targetAccounts is { Count: > 0 } && targetExternalIdsByAccount.Count == 0
            && confirmedAbsentAccounts.Count == 0 && technicalFailureCount > 0)
        {
            throw new InvalidOperationException(
                $"No se pudo capturar evidencia SQL: {technicalFailureCount} de {targetAccounts.Count} Cuenta(s) objetivo tuvieron un error técnico de identificación. "
                + string.Join(" ", technicalIdentityFailures.Keys.Take(2)));
        }
        var targetExternalIds = targetAccounts is null ? null : targetExternalIdsByAccount.Values.ToArray();
        var observationStartedAt = DateTimeOffset.UtcNow;
        using var sqlReadTiming = CertificationPerformanceSession.Measure("captura.sql.lecturaexterna", connector.PublicId);
        var observations = targetExternalIds is null
            ? await SqlReader(connector).ReadAccessesAsync(serializedConfiguration, cancellationToken)
            : targetExternalIds.Length == 0
                ? Array.Empty<ExternalSqlAccessObservation>()
                : await SqlReader(connector).ReadAccessesForExternalAccountIdsAsync(serializedConfiguration, targetExternalIds, cancellationToken);
        sqlReadTiming?.Complete(observations.Count);
        sqlReadTiming?.Dispose();
        using var sqlNormalizationTiming = CertificationPerformanceSession.Measure("captura.sql.normalizacion", connector.PublicId);
        if (targetExternalIds is not null && observations.Any(observation =>
                string.IsNullOrWhiteSpace(observation.ExternalAccountId)
                || !targetExternalIds.Contains(observation.ExternalAccountId, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException("La consulta SQL acotada devolvió una Cuenta sin ID externo o fuera del alcance de la certificación.");
        }
        var persons = scopedAccountIds is null ? await _db.Persons.ToListAsync(cancellationToken) : new List<Person>();
        var personsBySqlAccount = scopedAccountIds is null
            ? await ResolveSqlAccountOwnersAsync(connector, observations, persons, cancellationToken)
            : new Dictionary<string, Person>(StringComparer.Ordinal);
        var roles = await _db.TechnicalRoles.Where(x => x.ConnectorId == connector.Id).ToListAsync(cancellationToken);
        var roleResourceIds = roles.Where(x => x.TechnicalAccessResourceId.HasValue)
            .Select(x => x.TechnicalAccessResourceId!.Value)
            .Distinct()
            .ToArray();
        var roleResources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleResourceIds.Contains(x.Id)
                && x.TechnicalConnectionId == connector.TechnicalConnectionId)
            .ToListAsync(cancellationToken);
        var permissions = await _db.TechnicalPermissions.Where(x =>
            _db.TechnicalAccessResources.Any(resource => resource.Id == x.TechnicalAccessResourceId
                && resource.TechnicalConnectionId == connector.TechnicalConnectionId)
            && x.ConnectorId == connector.Id).ToListAsync(cancellationToken);
        var permissionResourceIds = permissions.Select(x => x.TechnicalAccessResourceId).Distinct().ToArray();
        var permissionResources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && permissionResourceIds.Contains(x.Id))
            .ToListAsync(cancellationToken);
        var accounts = await _db.Accounts.Where(x => x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId).ToListAsync(cancellationToken);
        var accountIds = accounts.Select(x => x.Id).ToArray();
        var linkedAccountIds = (await _db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => accountIds.Contains(x.AccountId) && x.ConnectorId == connector.Id).Select(x => x.AccountId)
            .ToArrayAsync(cancellationToken)).ToHashSet();
        var accountConnections = await _db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var source = $"Connector:{connector.Code}";
        var observedAssignmentKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var detectedAccountIds = new HashSet<long>();
        var detectedUnknownExternalIds = new HashSet<string>(StringComparer.Ordinal);
        var completeAccountIds = new HashSet<long>();
        var incompleteAccountIds = new HashSet<long>();
        var normalized = 0;
        var technicalAccessCount = 0;
        var unmapped = 0;
        var ambiguousAccesses = 0;
        var unresolvedAccounts = 0;
        // Una configuración incompleta o cambiada no acredita ausencia de accesos en certificación.
        if (tableMechanism is not null)
        {
            var tableAccesses = permissions.Where(x => x.Action == "SqlEntitlementTable")
                .Select(x => (x.BusinessApplicationId, TechnicalAccessResourceId: (long?)x.TechnicalAccessResourceId))
                .Concat(roles.Where(x => x.Action == "SqlEntitlementTable" && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                    .Select(x => (BusinessApplicationId: x.BusinessApplicationId
                        ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."), x.TechnicalAccessResourceId)));
            foreach (var access in tableAccesses)
            {
                var context = await SqlTableApplicationContext.ResolveAsync(_db, connector.Id, access.BusinessApplicationId, tableMechanism, cancellationToken);
                var resource = permissionResources.Concat(roleResources).FirstOrDefault(x => x.Id == access.TechnicalAccessResourceId);
                if (resource is null || !SqlCustomAccessIdentity.ScopeEquals(resource.ExternalScope, context.Scope))
                    throw new InvalidOperationException("No se puede acreditar cobertura SQL: el Recurso Técnico no coincide con el identificador externo configurado para la Aplicación.");
            }
        }
        var exhaustiveInventory = ExternalSqlReadService.HasExhaustiveInventory(configuration);
        var unresolvedTargetCount = targetAccounts is null ? 0 : targetAccounts.Count - targetExternalIdsByAccount.Count;
        var missingTargets = unresolvedTargetCount;
        var mechanisms = ConnectorAccessMechanisms.Read(connector);
        bool IsCovered(Guid? id, string? kind) => id.HasValue
            ? mechanisms.Any(x => x.Id == id && x.Enabled
                && (string.IsNullOrWhiteSpace(kind) || x.Kind == kind))
            : (First(configuration, "accountSource") is null or "Native")
              && (kind is "SqlDatabaseRole" or "SqlObjectGrant");
        var inventoryComplete = exhaustiveInventory
            && observations.All(x => x.CoverageComplete)
            && permissions.All(x => IsCovered(x.AccessMechanismId, x.Action))
            && roles.Where(x => x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                .All(x => IsCovered(x.AccessMechanismId, roleResources.FirstOrDefault(r => r.Id == x.TechnicalAccessResourceId)?.ExternalReferenceType));
        var accessCaptureComplete = inventoryComplete && observations.Count < MaximumCaptureRows && missingTargets == 0;
        var verifiedSqlRoutes = new HashSet<(long AccountId, long ApplicationId)>();
        if (exhaustiveInventory) completeAccountIds.UnionWith(targetExternalIdsByAccount.Keys);

        foreach (var observation in observations.Take(MaximumCaptureRows))
        {
            observationTracking?.ReleasePersisted();
            var hasAccess = !string.IsNullOrWhiteSpace(observation.AccessCode);
            var roleAmbiguous = false;
            var permissionAmbiguous = false;
            var role = hasAccess
                ? ResolveSqlTechnicalRole(observation, roles.Where(x => x.BusinessApplicationId is long applicationId && MatchesApplication(applicationId, observation)).ToArray(), roleResources, out roleAmbiguous)
                : null;
            var permission = hasAccess
                ? ResolveSqlTechnicalPermission(connector.Id, observation, permissions.Where(x => MatchesApplication(x.BusinessApplicationId, observation)).ToArray(), permissionResources,
                    out permissionAmbiguous)
                : null;
            var accessAmbiguous = roleAmbiguous || permissionAmbiguous
                || role is not null && permission is not null
                    && (role.BusinessApplicationId != permission.BusinessApplicationId
                        || role.Action != permission.Action || role.AccessRight != permission.AccessRight);
            var applicationId = accessAmbiguous ? null : role?.BusinessApplicationId ?? permission?.BusinessApplicationId;
            var application = applicationId.HasValue
                ? applications.FirstOrDefault(x => x.Id == applicationId.Value)
                : !hasAccess ? applications.FirstOrDefault() : null;
            // La certificación conserva la Persona de la Cuenta seleccionada. Sólo el
            // inventario general intenta correlacionar identidades nuevas.
            var observedIdentity = string.IsNullOrWhiteSpace(observation.ExternalAccountId)
                ? observation.UserName : observation.ExternalAccountId;
            var person = personsBySqlAccount.GetValueOrDefault(observedIdentity);
            var ownershipIsApplied = true;
            var identityAccountIds = string.IsNullOrEmpty(observation.ExternalAccountId) ? [] : accountConnections
                .Where(link => link.ExternalAccountId == observation.ExternalAccountId).Select(link => link.AccountId).ToArray();
            var nameMatches = accounts.Where(x => scopedAccountIds is not null
                ? targetExternalIdsByAccount.TryGetValue(x.Id, out var targetId) && targetId == observation.ExternalAccountId
                : identityAccountIds.Length > 0 ? identityAccountIds.Contains(x.Id)
                : string.Equals(x.Username, observation.UserName, StringComparison.Ordinal)
                  || accountConnections.Any(link => link.AccountId == x.Id
                      && string.Equals(link.ObservedAccountName, observation.UserName, StringComparison.Ordinal))).ToArray();
            var exactNameMatches = nameMatches
                .Where(x => accountConnections.Any(link => link.AccountId == x.Id))
                .ToArray();
            var unlinkedNameMatches = nameMatches.Where(x => !linkedAccountIds.Contains(x.Id)).ToArray();
            if (exactNameMatches.Length > 1 || (exactNameMatches.Length == 0 && unlinkedNameMatches.Length > 1))
            {
                unresolvedAccounts++;
                incompleteAccountIds.UnionWith(nameMatches.Select(x => x.Id));
                continue;
            }
            var account = exactNameMatches.SingleOrDefault() ?? unlinkedNameMatches.SingleOrDefault();
            if (account is not null && !string.IsNullOrEmpty(observation.ExternalAccountId)
                && accountConnections.Any(link => link.AccountId == account.Id && !string.IsNullOrEmpty(link.ExternalAccountId)
                    && link.ExternalAccountId != observation.ExternalAccountId))
            {
                unresolvedAccounts++;
                incompleteAccountIds.Add(account.Id);
                continue;
            }
            if (scopedAccountIds is not null && (account is null || !scopedAccountIds.Contains(account.Id)))
            {
                unresolvedAccounts++;
                incompleteAccountIds.UnionWith(targetExternalIdsByAccount
                    .Where(pair => pair.Value == observation.ExternalAccountId).Select(pair => pair.Key));
                continue;
            }
            if (account is null)
            {
                // El inventario registra la identidad externa; sólo el alta explícita
                // incorpora una Cuenta al catálogo gobernado de SATAxis.
                var externalId = string.IsNullOrEmpty(observation.ExternalAccountId)
                    ? observation.UserName : observation.ExternalAccountId;
                if (detectedUnknownExternalIds.Add(externalId))
                {
                    _db.DetectedAccounts.Add(new DetectedAccount
                    {
                        ConnectorRunId = run.Id,
                        ExternalId = externalId,
                        Username = observation.UserName,
                        Domain = First(configuration, "domain", "defaultDomain") ?? string.Empty,
                        Status = "Unknown",
                        RawJson = JsonSerializer.Serialize(observation)
                    });
                    normalized++;
                    unresolvedAccounts++;
                }
                continue;
            }
            else
            {
                if (!certificationCapture)
                {
                    if (person is not null && account.PersonId.HasValue && account.PersonId != person.Id)
                    {
                        unresolvedAccounts++;
                        incompleteAccountIds.Add(account.Id);
                        continue;
                    }
                    ownershipIsApplied = await LinkCapturedPersonAsync(account, person, cancellationToken);
                    account.Source = source;
                }
            }

            if (application is null || _accessImpact is null)
            {
                // Un acceso externo sin catálogo no invalida una identidad ya verificada
                // ni la lectura completa de sus permisos dentro del alcance.
                var identityVerified = _accessImpact is not null && ownershipIsApplied
                    && targetExternalIdsByAccount.TryGetValue(account.Id, out var verifiedId)
                    && verifiedId == observation.ExternalAccountId;
                if (!identityVerified || accessAmbiguous)
                {
                    unresolvedAccounts++;
                    incompleteAccountIds.Add(account.Id);
                }
                if (hasAccess)
                {
                    AddUnmappedSqlAccess(run.Id, account, observation,
                        accessAmbiguous ? "SQLAmbiguous" : "SQLUnmapped");
                    normalized++;
                    unmapped++;
                    if (accessAmbiguous) ambiguousAccesses++;
                    technicalAccessCount++;
                }
                continue;
            }
            var verifiedRoute = (AccountId: account.Id, ApplicationId: application.Id);
            if (!verifiedSqlRoutes.Contains(verifiedRoute))
            {
                if (!await CertificationPerformanceSession.MeasureAsync("captura.sql.verificacionruta", connector.PublicId,
                    () => _accessImpact.VerifyCapturedSqlAccountAsync(
                        account, connector, application.Id, run.Id, observation.UserName,
                        cancellationToken, observation.ExternalAccountId)))
                {
                    unresolvedAccounts++;
                    incompleteAccountIds.Add(account.Id);
                    continue;
                }
                verifiedSqlRoutes.Add(verifiedRoute);
            }
            accountConnections.RemoveAll(x => x.AccountId == account.Id);
            accountConnections.Add(await _db.AccountTechnicalConnections.AsNoTracking()
                .SingleAsync(x => x.AccountId == account.Id && x.ConnectorId == connector.Id, cancellationToken));

            if (detectedAccountIds.Add(account.Id))
            {
                _db.DetectedAccounts.Add(new DetectedAccount
                {
                    ConnectorRunId = run.Id,
                    AccountId = account.Id,
                    PersonId = account.PersonId,
                    ExternalId = accountConnections.Single(x => x.AccountId == account.Id).ExternalAccountId ?? observation.UserName,
                    Username = observation.UserName,
                    Domain = account.Domain ?? string.Empty,
                    Status = account.Status,
                    IsPrivileged = account.IsPrivileged,
                    RawJson = JsonSerializer.Serialize(observation)
                });
                normalized++;
            }

            // La observación pertenece al titular informado por el Conector. Si el cambio quedó
            // gobernado y pendiente, no crear todavía asignaciones bajo el titular anterior.
            if (!ownershipIsApplied)
            {
                accessCaptureComplete = false;
                incompleteAccountIds.Add(account.Id);
                continue;
            }

            completeAccountIds.Add(account.Id);

            if (role is not null)
            {
                var key = $"R|{account.Id}|{role.Id}";
                observedAssignmentKeys.Add(key);
                if (!_db.Database.IsSqlServer())
                    await UpsertObservedRoleAsync(account.Id, role.Id, source, observationStartedAt, cancellationToken);
                AddDetectedTechnicalAccess(
                    run.Id,
                    account,
                    role,
                    !observation.DirectPresent && observation.InheritedPresent ? "SQLRoleInherited" : "SQLRole",
                    null,
                    JsonSerializer.Serialize(observation),
                    observation.AccessCode,
                    observation.AccessCode,
                    observation.AccessCode);
                normalized++;
            }
            if (permission is not null)
            {
                var key = $"P|{account.Id}|{permission.Id}";
                observedAssignmentKeys.Add(key);
                if (!_db.Database.IsSqlServer())
                    await UpsertObservedPermissionAsync(account.Id, permission.Id, source, observationStartedAt, cancellationToken);
                AddDetectedTechnicalAccess(run.Id, account, permission,
                    !observation.DirectPresent && observation.InheritedPresent ? "SQLPermissionInherited" : "SQLPermission",
                    null, JsonSerializer.Serialize(observation));
                normalized++;
            }
            technicalAccessCount++;
        }

        if (targetAccounts is not null && exhaustiveInventory)
        {
            foreach (var target in targetAccounts)
            {
                if (!targetExternalIdsByAccount.TryGetValue(target.Id, out var externalId)
                    || incompleteAccountIds.Contains(target.Id) || !detectedAccountIds.Add(target.Id)) continue;
                _db.DetectedAccounts.Add(new DetectedAccount
                {
                    ConnectorRunId = run.Id,
                    AccountId = target.Id,
                    PersonId = target.PersonId,
                    ExternalId = externalId,
                    Username = target.Username,
                    Domain = target.Domain ?? string.Empty,
                    Status = target.Status,
                    IsPrivileged = target.IsPrivileged,
                    RawJson = JsonSerializer.Serialize(new { source = "SqlAccountLookup", externalId })
                });
                normalized++;
            }
        }

        if (unresolvedAccounts > 0)
        {
            accessCaptureComplete = false;
        }
        completeAccountIds = CompleteCapturedAccountIds(
            completeAccountIds, incompleteAccountIds, observations.Count, MaximumCaptureRows, scopedAccountIds);
        if (!inventoryComplete) completeAccountIds.Clear();
        if (!_db.Database.IsSqlServer() && accessCaptureComplete)
        {
            await RetireMissingObservedAssignmentsAsync(connector.TechnicalConnection.TechnicalPlatformId, source, observedAssignmentKeys, observationStartedAt, cancellationToken, scopedAccountIds);
        }
        else if (!_db.Database.IsSqlServer() && scopedAccountIds is not null && completeAccountIds.Count > 0)
        {
            await RetireMissingObservedAssignmentsAsync(connector.TechnicalConnection.TechnicalPlatformId, source,
                observedAssignmentKeys, observationStartedAt, cancellationToken, completeAccountIds);
        }
        AddSnapshot(
            run.Id,
            "SqlAccessInventory",
            new
            {
                coverage = accessCaptureComplete ? "Complete" : "Bounded",
                capturedAt = DateTimeOffset.UtcNow,
                assignments = observations,
                scopedAccountIds = scopedAccountIds?.OrderBy(x => x).ToArray(),
                completeAccountIds = completeAccountIds.OrderBy(x => x).ToArray(),
                missingTargets,
                confirmedAbsentAccounts
            },
            observations.Count);
        sqlNormalizationTiming?.Complete(Math.Min(observations.Count, MaximumCaptureRows));
        sqlNormalizationTiming?.Dispose();
        using var sqlSaveTiming = CertificationPerformanceSession.Measure("captura.sql.guardarobservaciones", connector.PublicId);
        await _db.SaveChangesAsync(cancellationToken);
        sqlSaveTiming?.Complete();
        sqlSaveTiming?.Dispose();
        if (_db.Database.IsSqlServer())
        {
            using var projectionTiming = CertificationPerformanceSession.Measure("captura.sql.proyeccion", connector.PublicId);
            IReadOnlyCollection<long>? retirementScope = accessCaptureComplete
                ? scopedAccountIds?.ToArray() ?? Array.Empty<long>()
                : scopedAccountIds is not null && completeAccountIds.Count > 0 ? completeAccountIds.ToArray() : null;
            await new ConnectorObservationProjectionWriter(_db, _failureContextOptions).ApplyAsync(
                connector.TechnicalConnection.TechnicalPlatformId, source, run.PublicId, observedAssignmentKeys,
                observationStartedAt, retirementScope, cancellationToken);
            projectionTiming?.Complete(observedAssignmentKeys.Count);
        }
        var warningList = new List<CaptureWarning>();
        if (unmapped > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnmappedAccess,
                $"{unmapped} acceso(s) externo(s) no pudieron atribuirse al catálogo SATAxis; {ambiguousAccesses} tienen más de un destino posible."));
        }
        if (unresolvedAccounts > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnresolvedAccount,
                $"{unresolvedAccounts} observación(es) SQL no pudieron asociarse a una Cuenta de esta conexión sin ambigüedad; no se atribuyeron sus accesos."));
        }
        if (missingTargets > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnresolvedAccount,
                $"No se pudo resolver de forma única la identidad externa de {unresolvedTargetCount} de {targetAccounts!.Count} Cuenta(s) objetivo."));
        }
        if (technicalFailureCount > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.IdentityResolutionError,
                $"La identificación externa falló técnicamente para {technicalFailureCount} de {targetAccounts!.Count} Cuenta(s) objetivo. "
                + string.Join(" ", technicalIdentityFailures.Keys.Take(2))));
        }
        if (!accessCaptureComplete)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.IncompleteCoverage,
                "La captura SQL no tuvo cobertura completa; no se marcaron accesos anteriores como ausentes."));
        }
        var assignmentCount = observations.Count(x => !string.IsNullOrWhiteSpace(x.AccessCode));
        return new CaptureResult(observations.Count, normalized,
            $"Evidencia SQL capturada: {detectedAccountIds.Count} Cuenta(s) y {assignmentCount} asignación(es).",
            warningList,
            AccountCount: detectedAccountIds.Count,
            AssignmentCount: assignmentCount,
            TechnicalAccessCount: technicalAccessCount);
    }

    private void AddUnmappedSqlAccess(long runId, Account account,
        ExternalSqlAccessObservation observation, string source)
    {
        _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
        {
            ConnectorRunId = runId,
            PersonId = account.PersonId,
            AccountId = account.Id,
            TechnicalPlatformId = account.TechnicalPlatformId,
            ExternalTechnicalAccessId = observation.AccessCode,
            TechnicalAccessCode = observation.AccessCode,
            TechnicalAccessName = observation.AccessCode,
            Source = source,
            RawJson = JsonSerializer.Serialize(observation)
        });
    }

    private static TechnicalRole? ResolveSqlTechnicalRole(
        ExternalSqlAccessObservation observation,
        IReadOnlyList<TechnicalRole> roles,
        IReadOnlyList<TechnicalAccessResource> resources,
        out bool ambiguous)
    {
        ambiguous = false;
        var resourcesById = resources.ToDictionary(x => x.Id);
        var physicalRoles = roles.Where(role =>
            TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
                == TechnicalRoleMaterializationModes.PlatformEntitlement
            && role.TechnicalAccessResourceId.HasValue
            && resourcesById.ContainsKey(role.TechnicalAccessResourceId.Value));
        var candidates = physicalRoles.Where(role =>
                (!observation.AccessMechanismId.HasValue || role.AccessMechanismId == observation.AccessMechanismId)
                && MatchesSqlResourceIdentity(resourcesById[role.TechnicalAccessResourceId!.Value], observation)
                && string.Equals(role.AccessRight, observation.AccessRight, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(x => x.Id)
            .ToArray();
        ambiguous = candidates.Length > 1;
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static TechnicalPermission? ResolveSqlTechnicalPermission(
        long connectorId,
        ExternalSqlAccessObservation observation,
        IReadOnlyList<TechnicalPermission> permissions,
        IReadOnlyList<TechnicalAccessResource> resources,
        out bool ambiguous
    )
    {
        ambiguous = false;
        var resourcesById = resources.ToDictionary(x => x.Id);
        var candidates = permissions
            .Where(permission => permission.ConnectorId == connectorId
                && (!observation.AccessMechanismId.HasValue || permission.AccessMechanismId == observation.AccessMechanismId)
                && resourcesById.TryGetValue(permission.TechnicalAccessResourceId, out var resource)
                && MatchesSqlResourceIdentity(resource, observation)
                && string.Equals(permission.AccessRight, observation.AccessRight, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(permission => permission.Id)
            .ToArray();
        ambiguous = candidates.Length > 1;
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static bool MatchesSqlResourceIdentity(
        TechnicalAccessResource resource,
        ExternalSqlAccessObservation observation
    )
    {
        if (resource.ExternalReferenceType == "SqlCustomCommand"
            || !string.IsNullOrWhiteSpace(observation.ExternalReferenceType)
            || !string.IsNullOrWhiteSpace(observation.ExternalScope))
        {
            return SqlCustomAccessIdentity.MatchesReference(resource, observation.AccessCode,
                observation.ExternalReferenceType, observation.ExternalScope);
        }
        return new[]
            {
                resource.ExternalReference,
                resource.ResolvedExternalReference,
                resource.ResourcePath,
                resource.ResolvedResourcePath
            }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Any(x => string.Equals(x, observation.AccessCode, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<CaptureResult> CaptureActiveDirectoryAsync(
        Connector connector,
        ConnectorRun run,
        IReadOnlyDictionary<string, string> configuration,
        IReadOnlySet<long>? scopedAccountIds,
        bool certificationCapture,
        ConnectorObservationTrackingScope? observationTracking,
        CancellationToken cancellationToken
    )
    {
        if (connector.TechnicalConnectionId <= 0)
        {
            throw new InvalidOperationException("El conector Active Directory no tiene Plataforma Técnica asociada.");
        }

        var targetAccounts = scopedAccountIds is null
            ? null
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && scopedAccountIds.Contains(x.Id)
                            && x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId)
                .ToListAsync(cancellationToken);
        if (targetAccounts is not null && targetAccounts.Count != scopedAccountIds!.Count)
        {
            throw new InvalidOperationException("El alcance AD contiene Cuentas que dejaron de pertenecer a la Plataforma Técnica.");
        }
        var observationStartedAt = DateTimeOffset.UtcNow;
        var confirmedAbsentAccounts = new List<CertificationExternalAccountAbsence>();
        using var adReadTiming = CertificationPerformanceSession.Measure("captura.ad.lecturaexterna", connector.PublicId);
        var rows = await ReadActiveDirectoryAsync(connector, configuration, MaximumCaptureRows, cancellationToken,
            targetAccounts, confirmedAbsentAccounts);
        adReadTiming?.Complete(rows.Count);
        adReadTiming?.Dispose();
        using var adNormalizationTiming = CertificationPerformanceSession.Measure("captura.ad.normalizacion", connector.PublicId);
        var persons = await _db.Persons.ToListAsync(cancellationToken);
        var accounts = await _db.Accounts.Where(x => x.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId).ToListAsync(cancellationToken);
        var accountIds = accounts.Select(x => x.Id).ToArray();
        var linkedAccountIds = (await _db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => accountIds.Contains(x.AccountId) && x.ConnectorId == connector.Id).Select(x => x.AccountId)
            .ToArrayAsync(cancellationToken)).ToHashSet();
        var accountConnections = await _db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.ConnectorId == connector.Id)
            .ToListAsync(cancellationToken);
        var roles = await _db.TechnicalRoles.Where(x => x.ConnectorId == connector.Id).ToListAsync(cancellationToken);
        var technicalResources = await _db.TechnicalAccessResources
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId)
            .ToListAsync(cancellationToken);
        var technicalResourceIds = technicalResources.Select(x => x.Id).ToArray();
        var permissions = await _db.TechnicalPermissions
            .Where(x => x.ConnectorId == connector.Id && technicalResourceIds.Contains(x.TechnicalAccessResourceId))
            .ToListAsync(cancellationToken);
        var connectorApplicationIds = await _db.BusinessApplicationConnectors
            .Where(x => x.ConnectorId == connector.Id)
            .Select(x => x.BusinessApplicationId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var inferredApplicationId = connectorApplicationIds.Count == 1
            ? connectorApplicationIds[0]
            : (long?)null;
        var source = $"Connector:{connector.Code}";
        var observedAssignmentKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var detectedTechnicalAccessKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var completeAccountIds = new HashSet<long>();
        var ambiguousAccountIds = new HashSet<long>();
        var incompleteAccountIds = new HashSet<long>();
        var normalized = 0;
        var unmappedAccesses = 0;
        var ambiguousAccesses = 0;
        var unresolvedAccounts = 0;
        var matchedAccounts = 0;
        var missingTargets = targetAccounts?.Count(target =>
        {
            var stableLinks = accountConnections.Where(connection => connection.AccountId == target.Id
                && (connection.ExternalAccountIdType?.Contains("SID", StringComparison.OrdinalIgnoreCase) == true
                    || connection.ExternalAccountIdType?.Contains("GUID", StringComparison.OrdinalIgnoreCase) == true))
                .ToArray();
            return !rows.Any(row => stableLinks.Length > 0
                ? stableLinks.Any(connection => string.Equals(connection.ExternalAccountId, row.SecurityIdentifier, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(connection.ExternalAccountId, row.ObjectId, StringComparison.OrdinalIgnoreCase))
                : string.Equals(row.UserName, target.Username, StringComparison.OrdinalIgnoreCase));
        }) ?? 0;
        var accessCaptureComplete = rows.Count < MaximumCaptureRows && missingTargets == 0
            && rows.All(row => row.GroupsComplete);

        foreach (var row in rows)
        {
            observationTracking?.ReleasePersisted();
            // El identificador recibido desde Active Directory es autoritativo. No se
            // normaliza ni se reemplaza por el algoritmo de usuarios de demostración.
            var sourceUsername = row.UserName.Trim();
            if (string.IsNullOrWhiteSpace(sourceUsername))
            {
                throw new InvalidOperationException("Active Directory devolvió una cuenta sin sAMAccountName/userPrincipalName.");
            }
            var person = ResolvePerson(persons, row.EmployeeNumber, sourceUsername, row.Email);
            var stableMatches = accountConnections
                .Where(x => !string.IsNullOrWhiteSpace(x.ExternalAccountId)
                            && (string.Equals(x.ExternalAccountId, row.SecurityIdentifier, StringComparison.OrdinalIgnoreCase)
                                || (!string.IsNullOrWhiteSpace(row.ObjectId)
                                    && string.Equals(x.ExternalAccountId, row.ObjectId, StringComparison.OrdinalIgnoreCase))))
                .Select(x => accounts.FirstOrDefault(account => account.Id == x.AccountId))
                .Where(x => x is not null)
                .DistinctBy(x => x!.Id)
                .ToArray();
            var nameMatches = accounts
                .Where(x => string.Equals(x.Username, sourceUsername, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var exactNameMatches = nameMatches
                .Where(x => accountConnections.Any(link => link.AccountId == x.Id))
                .ToArray();
            var unlinkedNameMatches = nameMatches.Where(x => !linkedAccountIds.Contains(x.Id)).ToArray();
            var legacyCapturedAccount = unlinkedNameMatches.Length == 1
                                        && exactNameMatches.Length == 0
                                        && string.Equals(unlinkedNameMatches[0].Source, source, StringComparison.OrdinalIgnoreCase)
                ? unlinkedNameMatches[0]
                : null;
            var unresolvedTargetAccount = unlinkedNameMatches.Length == 1
                                          && exactNameMatches.Length == 0
                                          && legacyCapturedAccount is null
                                          && scopedAccountIds?.Contains(unlinkedNameMatches[0].Id) == true
                                          && IsVerifiedUnlinkedTarget(unlinkedNameMatches[0], person, row.EmployeeNumber)
                ? unlinkedNameMatches[0]
                : null;
            if (string.IsNullOrWhiteSpace(row.SecurityIdentifier)
                || stableMatches.Length > 1
                || (stableMatches.Length == 1 && legacyCapturedAccount is not null
                    && stableMatches[0]!.Id != legacyCapturedAccount.Id)
                || (stableMatches.Length == 0 && (exactNameMatches.Length > 1
                    || (exactNameMatches.Length == 0 && unlinkedNameMatches.Length > 1)
                    || (unlinkedNameMatches.Length == 1 && exactNameMatches.Length == 0
                        && legacyCapturedAccount is null && unresolvedTargetAccount is null))))
            {
                unresolvedAccounts++;
                incompleteAccountIds.UnionWith(stableMatches.Where(x => x is not null).Select(x => x!.Id));
                incompleteAccountIds.UnionWith(nameMatches.Select(x => x.Id));
                continue;
            }
            var account = stableMatches.Length == 1
                ? stableMatches[0]
                : exactNameMatches.Length == 1 ? exactNameMatches[0] : legacyCapturedAccount ?? unresolvedTargetAccount;
            if (scopedAccountIds is not null && (account is null || !scopedAccountIds.Contains(account.Id)))
            {
                unresolvedAccounts++;
                if (account is not null)
                {
                    incompleteAccountIds.Add(account.Id);
                }
                continue;
            }
            if (account is null)
            {
                _db.DetectedIdentities.Add(new DetectedIdentity
                {
                    ConnectorRunId = run.Id,
                    ExternalId = row.ObjectId,
                    EmployeeNumber = row.EmployeeNumber,
                    DisplayName = row.DisplayName,
                    Email = row.Email,
                    Status = row.Disabled ? "Disabled" : "Active",
                    RawJson = JsonSerializer.Serialize(new { row.DistinguishedName, row.SecurityIdentifier, row.PrimaryGroupSid,
                        membershipScope = "DirectMembership", primaryGroupManaged = false })
                });
                _db.DetectedAccounts.Add(new DetectedAccount
                {
                    ConnectorRunId = run.Id,
                    ExternalId = row.ObjectId.Length > 0 ? row.ObjectId : sourceUsername,
                    Username = sourceUsername,
                    Domain = First(configuration, "domain", "defaultDomain") ?? string.Empty,
                    Status = row.Disabled ? "Disabled" : "Active",
                    RawJson = JsonSerializer.Serialize(new { row.DistinguishedName, row.SecurityIdentifier, row.PrimaryGroupSid,
                        membershipScope = "DirectMembership", primaryGroupManaged = false })
                });
                normalized += 2;
                unresolvedAccounts++;
                continue;
            }
            if (_accessImpact is null
                || !await CertificationPerformanceSession.MeasureAsync("captura.ad.verificacionidentidad", connector.PublicId,
                    () => _accessImpact.VerifyCapturedActiveDirectoryAccountAsync(
                    account, connector, run.Id, row.SecurityIdentifier, row.ObjectId,
                    sourceUsername, row.Disabled ? "Disabled" : "Active",
                    row.DistinguishedName, legacyCapturedAccount is not null
                        || unresolvedTargetAccount is not null, cancellationToken)))
            {
                unresolvedAccounts++;
                incompleteAccountIds.Add(account.Id);
                continue;
            }
            if (legacyCapturedAccount is not null || unresolvedTargetAccount is not null)
            {
                accountConnections.Add(new AccountTechnicalConnection
                {
                    AccountId = account.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId,
                    ConnectorId = connector.Id,
                    ExternalAccountId = row.SecurityIdentifier,
                    ExternalAccountIdType = "SID"
                });
            }
            var ownershipIsApplied = true;
            if (!certificationCapture)
            {
                ownershipIsApplied = await LinkCapturedPersonAsync(account, person, cancellationToken);
                account.Username = sourceUsername; // conserva también la capitalización publicada por AD
                account.Status = row.Disabled ? "Disabled" : "Active";
                account.Source = source;
            }
            else
            {
                ownershipIsApplied = person is null || account.PersonId == person.Id;
            }

            _db.DetectedIdentities.Add(new DetectedIdentity
            {
                ConnectorRunId = run.Id,
                PersonId = person?.Id,
                ExternalId = row.ObjectId,
                EmployeeNumber = row.EmployeeNumber,
                DisplayName = row.DisplayName,
                Email = row.Email,
                Status = row.Disabled ? "Disabled" : "Active",
                RawJson = JsonSerializer.Serialize(new { row.DistinguishedName, row.SecurityIdentifier, row.PrimaryGroupSid,
                    membershipScope = "DirectMembership", primaryGroupManaged = false })
            });
            _db.DetectedAccounts.Add(new DetectedAccount
            {
                ConnectorRunId = run.Id,
                AccountId = account.Id,
                PersonId = account.PersonId,
                ExternalId = row.ObjectId.Length > 0 ? row.ObjectId : sourceUsername,
                Username = sourceUsername,
                Domain = account.Domain ?? string.Empty,
                Status = row.Disabled ? "Disabled" : "Active",
                IsPrivileged = account.IsPrivileged,
                RawJson = JsonSerializer.Serialize(new { row.DistinguishedName, row.SecurityIdentifier, row.PrimaryGroupSid,
                    membershipScope = "DirectMembership", primaryGroupManaged = false })
            });
            normalized += 2;
            matchedAccounts++;

            if (!row.GroupsComplete)
            {
                incompleteAccountIds.Add(account.Id);
            }

            // No atribuir accesos del nuevo titular a la Persona anterior mientras la tarea
            // gobernada de titularidad todavía no fue aplicada por el Worker.
            if (!ownershipIsApplied)
            {
                accessCaptureComplete = false;
                incompleteAccountIds.Add(account.Id);
                continue;
            }

            foreach (var externalGroup in row.Groups)
            {
                var commonName = ExtractCommonName(externalGroup);
                var directPermissions = ResolveActiveDirectoryPermissions(
                    connector.Id,
                    externalGroup,
                    commonName,
                    technicalResources,
                    permissions);
                var role = ResolveActiveDirectoryRole(
                    externalGroup,
                    commonName,
                    roles,
                    technicalResources);
                if (role is not null && directPermissions.Count == 0)
                {
                    observedAssignmentKeys.Add($"R|{account.Id}|{role.Id}");
                    if (!_db.Database.IsSqlServer())
                        await UpsertObservedRoleAsync(account.Id, role.Id, source, observationStartedAt, cancellationToken);
                    if (AddDetectedTechnicalAccess(
                            run.Id,
                            account,
                            role,
                            "ADAccess",
                            detectedTechnicalAccessKeys,
                            externalGroup,
                            commonName,
                            commonName))
                    {
                        normalized++;
                    }
                    continue;
                }

                if (role is null && directPermissions.Count == 1)
                {
                    var permission = directPermissions[0];
                    observedAssignmentKeys.Add($"P|{account.Id}|{permission.Id}");
                    if (!_db.Database.IsSqlServer())
                        await UpsertObservedPermissionAsync(account.Id, permission.Id, source, observationStartedAt, cancellationToken);
                    if (AddDetectedTechnicalAccess(
                            run.Id,
                            account,
                            permission,
                            "ADAccess",
                            detectedTechnicalAccessKeys,
                            externalGroup,
                            commonName,
                            commonName))
                    {
                        normalized++;
                    }
                    continue;
                }

                var ambiguousAccess = directPermissions.Count > 1 || role is not null;
                if (AddUnmappedDetectedTechnicalAccess(
                        run.Id,
                        account,
                        inferredApplicationId,
                        externalGroup,
                        commonName,
                        commonName,
                        ambiguousAccess ? "ADAccessAmbiguous" : "ADAccessUnmapped",
                        detectedTechnicalAccessKeys,
                        JsonSerializer.Serialize(new { userName = sourceUsername, group = externalGroup })))
                {
                    normalized++;
                }
                if (ambiguousAccess)
                {
                    ambiguousAccesses++;
                    ambiguousAccountIds.Add(account.Id);
                    completeAccountIds.Remove(account.Id);
                }
                else
                {
                    unmappedAccesses++;
                }
            }
            if (!ambiguousAccountIds.Contains(account.Id))
            {
                completeAccountIds.Add(account.Id);
            }
        }

        if (unresolvedAccounts > 0)
        {
            accessCaptureComplete = false;
        }
        if (ambiguousAccesses > 0)
        {
            accessCaptureComplete = false;
        }
        incompleteAccountIds.UnionWith(ambiguousAccountIds);
        completeAccountIds = CompleteCapturedAccountIds(
            completeAccountIds, incompleteAccountIds, rows.Count, MaximumCaptureRows, scopedAccountIds);
        if (!_db.Database.IsSqlServer() && accessCaptureComplete)
        {
            await RetireMissingObservedAssignmentsAsync(connector.TechnicalConnection.TechnicalPlatformId, source, observedAssignmentKeys, observationStartedAt, cancellationToken, scopedAccountIds);
        }
        else if (!_db.Database.IsSqlServer() && scopedAccountIds is not null && completeAccountIds.Count > 0)
        {
            await RetireMissingObservedAssignmentsAsync(connector.TechnicalConnection.TechnicalPlatformId, source,
                observedAssignmentKeys, observationStartedAt, cancellationToken, completeAccountIds);
        }
        AddSnapshot(
            run.Id,
            "ActiveDirectoryInventory",
            new
            {
                coverage = accessCaptureComplete ? "Complete" : "Bounded",
                capturedAt = DateTimeOffset.UtcNow,
                identities = rows.Select(x => new { x.UserName, x.EmployeeNumber, x.Email, x.Groups, x.GroupsComplete, x.PrimaryGroupSid }),
                scopedAccountIds = scopedAccountIds?.OrderBy(x => x).ToArray(),
                completeAccountIds = completeAccountIds.OrderBy(x => x).ToArray(),
                missingTargets,
                confirmedAbsentAccounts
            },
            rows.Count);
        adNormalizationTiming?.Complete(rows.Count);
        adNormalizationTiming?.Dispose();
        using var adSaveTiming = CertificationPerformanceSession.Measure("captura.ad.guardarobservaciones", connector.PublicId);
        await _db.SaveChangesAsync(cancellationToken);
        adSaveTiming?.Complete();
        adSaveTiming?.Dispose();
        if (_db.Database.IsSqlServer())
        {
            using var projectionTiming = CertificationPerformanceSession.Measure("captura.ad.proyeccion", connector.PublicId);
            IReadOnlyCollection<long>? retirementScope = accessCaptureComplete
                ? scopedAccountIds?.ToArray() ?? Array.Empty<long>()
                : scopedAccountIds is not null && completeAccountIds.Count > 0 ? completeAccountIds.ToArray() : null;
            await new ConnectorObservationProjectionWriter(_db, _failureContextOptions).ApplyAsync(
                connector.TechnicalConnection.TechnicalPlatformId, source, run.PublicId, observedAssignmentKeys,
                observationStartedAt, retirementScope, cancellationToken);
            projectionTiming?.Complete(observedAssignmentKeys.Count);
        }
        var warningList = new List<CaptureWarning>();
        if (unmappedAccesses > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnmappedAccess,
                $"{unmappedAccesses} acceso(s) de Active Directory no tienen correspondencia con el catálogo de Roles y Permisos Técnicos."));
        }
        if (ambiguousAccesses > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.AmbiguousAccess,
                $"{ambiguousAccesses} acceso(s) de Active Directory coinciden con más de un Rol Técnico o Permiso Técnico; no se atribuyeron."));
        }
        if (unresolvedAccounts > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnresolvedAccount,
                $"{unresolvedAccounts} Cuenta(s) de Active Directory no pudieron vincularse de forma inequívoca con su identidad externa; sus accesos no se atribuyeron a una Cuenta interna."));
        }
        if (missingTargets > 0)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.UnresolvedAccount,
                $"{missingTargets} Cuenta(s) objetivo quedaron fuera de la evidencia AD por identidad ausente o filtro incompatible."));
        }
        if (!accessCaptureComplete)
        {
            warningList.Add(new CaptureWarning(ConnectorCaptureWarningCodes.IncompleteCoverage,
                rows.Any(row => !row.GroupsComplete)
                    ? "Active Directory devolvió membresías por rangos. Se conservaron las recibidas, pero no se dedujeron ausencias para esas Cuentas."
                    : "La captura de identidades y accesos de Active Directory no tuvo cobertura completa; no se marcaron accesos anteriores como ausentes."));
        }
        return new CaptureResult(
            rows.Count,
            normalized,
            $"Evidencia Active Directory capturada: {rows.Count} identidades y sus accesos informados.",
            warningList,
            IdentityCount: rows.Count,
            AccountCount: matchedAccounts,
            TechnicalAccessCount: normalized - (matchedAccounts * 2));
    }

    private static IReadOnlyList<TechnicalPermission> ResolveActiveDirectoryPermissions(
        long connectorId,
        string externalGroup,
        string commonName,
        IReadOnlyList<TechnicalAccessResource> resources,
        IReadOnlyList<TechnicalPermission> permissions
    )
    {
        var resourceIds = resources
            .Where(resource => string.Equals(resource.ResourceType, TechnicalAccessResourceTypes.ActiveDirectoryGroup, StringComparison.OrdinalIgnoreCase)
                && (MatchesActiveDirectoryGroupReference(resource.ExternalReference, externalGroup, commonName)
                    || MatchesActiveDirectoryGroupReference(resource.ResourcePath, externalGroup, commonName)
                    || MatchesActiveDirectoryGroupReference(resource.ResolvedResourcePath, externalGroup, commonName)))
            .Select(resource => resource.Id)
            .ToHashSet();

        return permissions
            .Where(permission => permission.ConnectorId == connectorId
                && string.Equals(permission.Action, "AdGroupMembership", StringComparison.OrdinalIgnoreCase)
                && resourceIds.Contains(permission.TechnicalAccessResourceId))
            .DistinctBy(permission => permission.Id)
            .ToList();
    }

    private static bool MatchesActiveDirectoryGroupReference(
        string? value,
        string externalGroup,
        string commonName
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        var normalized = value.Trim()
            .Replace("AD:GROUPS:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("AD:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        return string.Equals(normalized, commonName, StringComparison.OrdinalIgnoreCase)
               || string.Equals(normalized, externalGroup, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<AdRow>> ReadActiveDirectoryAsync(
        Connector connector,
        IReadOnlyDictionary<string, string> configuration,
        int limit,
        CancellationToken cancellationToken,
        IReadOnlyList<Account>? targetAccounts = null,
        ICollection<CertificationExternalAccountAbsence>? confirmedAbsentAccounts = null
    )
    {

        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();        var server = First(configuration, "server", "ldapServer", "host")
                     ?? throw new InvalidOperationException("Servidor LDAP es obligatorio.");
        var useSsl = ReadBool(configuration, false, "useSsl", "ssl", "ldaps");
        var port = ReadInt(configuration, useSsl ? 636 : 389, "port", "ldapPort");
        var baseDn = First(configuration, "baseDn", "searchBaseDn")
                     ?? throw new InvalidOperationException("Base DN es obligatoria para capturar Active Directory.");
        var bindUser = First(configuration, "bindUser", "username", "serviceAccount") ?? string.Empty;
        var bindPassword = First(configuration, "bindPassword", "password") ?? string.Empty;
        var authenticationType = First(configuration, "ldapAuthentication", "authenticationType", "authType");
        var domain = ActiveDirectoryLdapConnectionFactory.ResolveCredentialDomain(
            authenticationType,
            First(configuration, "domainDns"),
            First(configuration, "domainNetbios", "domain", "defaultDomain"));
        var timeout = Math.Clamp(ReadInt(configuration, 30, "timeoutSeconds", "timeout"), 5, 120);
        var filter = ResolveActiveDirectoryUserFilter(configuration);
        var employeeAttribute = First(configuration, "employeeNumberAttribute", "employeeAttribute") ?? "employeeID";
        var accountAttribute = First(configuration, "accountAttribute", "userNameAttribute") ?? "sAMAccountName";
        if (accountAttribute.Length == 0 || !char.IsLetter(accountAttribute[0])
            || accountAttribute.Any(character => !char.IsLetterOrDigit(character) && character != '-'))
        {
            throw new InvalidOperationException("El atributo de Cuenta AD configurado no es válido.");
        }
        var groupAttribute = First(configuration, "groupAttribute") ?? "memberOf";
        var emailAttribute = First(configuration, "emailAttribute") ?? "mail";
        var displayAttribute = First(configuration, "displayNameAttribute") ?? "displayName";
        var trustAll = ReadBool(configuration, false, "trustAllCertificates");

        using var connection = ActiveDirectoryLdapConnectionFactory.Open(
            server, port, useSsl, trustAll, timeout, authenticationType, bindUser, bindPassword, domain);

        var rows = new List<AdRow>();
        var pageSize = Math.Min(1000, Math.Max(100, limit));
        var filters = targetAccounts is null
            ? new[] { filter }
            : await ResolveActiveDirectoryTargetFiltersAsync(
                connector, connection, baseDn, filter, accountAttribute, targetAccounts, cancellationToken,
                confirmedAbsentAccounts);
        foreach (var scopedFilter in filters)
        {
            var pageControl = new PageResultRequestControl(pageSize);
            var request = new SearchRequest(baseDn, scopedFilter, SearchScope.Subtree,
                accountAttribute, employeeAttribute, displayAttribute, emailAttribute, groupAttribute,
                "distinguishedName", "objectGUID", "objectSid", "userAccountControl", "primaryGroupID");
            request.Controls.Add(pageControl);
            while (rows.Count < limit)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var response = (SearchResponse)connection.SendRequest(request, TimeSpan.FromSeconds(timeout));
                foreach (SearchResultEntry entry in response.Entries)
                {
                    if (rows.Count >= limit)
                    {
                        break;
                    }
                    var userName = Attribute(entry, accountAttribute);
                    if (string.IsNullOrWhiteSpace(userName))
                    {
                        continue;
                    }
                    rows.Add(new AdRow(
                        userName,
                        Attribute(entry, employeeAttribute) ?? string.Empty,
                        Attribute(entry, displayAttribute) ?? userName,
                        Attribute(entry, emailAttribute) ?? string.Empty,
                        entry.DistinguishedName ?? string.Empty,
                        GuidAttribute(entry, "objectGUID"),
                        SidAttribute(entry, "objectSid"),
                        IsDisabled(entry),
                        ActiveDirectoryMembershipReader.PrimaryGroupSid(SidAttribute(entry, "objectSid"),
                            Attribute(entry, "primaryGroupID") ?? string.Empty),
                        ReadActiveDirectoryGroups(entry.Attributes.AttributeNames.Cast<string>()
                            .Where(name => IsDirectoryGroupAttribute(name, groupAttribute))
                            .ToDictionary(name => name, name => AttributeValues(entry, name)), groupAttribute)));
                }
                var pageResponse = response.Controls.OfType<PageResultResponseControl>().FirstOrDefault();
                if (pageResponse?.Cookie is not { Length: > 0 })
                {
                    break;
                }
                pageControl.Cookie = pageResponse.Cookie;
            }
        }
        return rows;
    }

    private async Task<ConnectorCaptureLock?> AcquireConnectorCaptureLockAsync(long connectorId, CancellationToken cancellationToken)
    {
        if (!_db.Database.IsSqlServer())
        {
            return null;
        }
        var builder = new SqlConnectionStringBuilder(_db.Database.GetConnectionString()) { Pooling = false };
        var connection = new SqlConnection(builder.ConnectionString);
        var resource = $"SATAxis:ConnectorCapture:{connectorId}";
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 330;
            command.CommandText = "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 300000; SELECT @result;";
            command.Parameters.Add(new SqlParameter("@resource", System.Data.SqlDbType.NVarChar, 255)
            {
                Value = resource
            });
            var result = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
            if (result < 0)
            {
                throw new InvalidOperationException($"No se pudo reservar el Conector {connectorId} para capturar evidencia (código {result}).");
            }
            return new ConnectorCaptureLock(connection, resource);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class ConnectorCaptureLock(SqlConnection connection, string resource) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "EXEC sys.sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";
                command.Parameters.Add(new SqlParameter("@resource", System.Data.SqlDbType.NVarChar, 255)
                {
                    Value = resource
                });
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }

    private async Task<IReadOnlyList<string>> ResolveActiveDirectoryTargetFiltersAsync(
        Connector connector,
        LdapConnection connection,
        string baseDn,
        string baseFilter,
        string accountAttribute,
        IReadOnlyList<Account> targetAccounts,
        CancellationToken cancellationToken,
        ICollection<CertificationExternalAccountAbsence>? confirmedAbsentAccounts = null)
    {
        var accountIds = targetAccounts.Select(x => x.Id).ToArray();
        var links = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id
                        && accountIds.Contains(x.AccountId))
            .ToListAsync(cancellationToken);
        var sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in targetAccounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stableIds = links.Where(x => x.AccountId == account.Id
                    && !string.IsNullOrWhiteSpace(x.ExternalAccountId)
                    && (x.ExternalAccountIdType?.Contains("SID", StringComparison.OrdinalIgnoreCase) == true
                        || x.ExternalAccountIdType?.Contains("GUID", StringComparison.OrdinalIgnoreCase) == true))
                .Select(x => (ExternalAccountId: x.ExternalAccountId!, ExternalAccountIdType: x.ExternalAccountIdType!))
                .Distinct().ToArray();
            if (stableIds.Length > 1)
            {
                throw new InvalidOperationException($"La Cuenta {account.Username} tiene más de una identidad externa estable en el Conector AD.");
            }
            var identityFilter = stableIds.Length == 1
                ? BuildActiveDirectoryStableFilter(stableIds[0].ExternalAccountId, stableIds[0].ExternalAccountIdType)
                : $"({accountAttribute}={EscapeLdapFilterValue(account.Username)})";
            var request = new SearchRequest(baseDn, $"(&{baseFilter}{identityFilter})", SearchScope.Subtree,
                "objectSid", "objectGUID", accountAttribute) { SizeLimit = 2 };
            var response = (SearchResponse)connection.SendRequest(request);
            if (response.Entries.Count > 1)
            {
                throw new InvalidOperationException($"La búsqueda AD de {account.Username} devolvió más de una Cuenta.");
            }
            if (response.Entries.Count == 0)
            {
                var link = links.SingleOrDefault(x => x.AccountId == account.Id);
                if (confirmedAbsentAccounts is not null && stableIds.Length == 1 && link is not null)
                {
                    var absence = ConfirmActiveDirectoryAccountAbsence(connection, connector, account, link, identityFilter);
                    if (absence is not null) confirmedAbsentAccounts.Add(absence);
                }
                continue;
            }
            var sid = SidAttribute(response.Entries[0], "objectSid");
            if (string.IsNullOrWhiteSpace(sid) || !sids.Add(sid))
            {
                throw new InvalidOperationException($"La Cuenta {account.Username} no tiene un SID único verificable en AD.");
            }
        }
        return sids.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Chunk(64)
            .Select(chunk => ComposeActiveDirectoryTargetFilter(baseFilter, chunk))
            .ToArray();
    }

    private static CertificationExternalAccountAbsence? ConfirmActiveDirectoryAccountAbsence(
        LdapConnection connection, Connector connector, Account account, AccountTechnicalConnection link,
        string identityFilter)
    {
        if (link.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Verified
            || AccountIdentityContinuity.RequiresRevalidation(link,
                ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope)) return null;
        var root = (SearchResponse)connection.SendRequest(new SearchRequest(string.Empty,
            "(objectClass=*)", SearchScope.Base, "defaultNamingContext"));
        var namingContext = root.Entries.Count == 1 ? Attribute(root.Entries[0], "defaultNamingContext") : null;
        if (string.IsNullOrWhiteSpace(namingContext) || root.ResultCode != ResultCode.Success
            || root.References.Count != 0) return null;
        // Buscar la identidad estable en todo su dominio, sin filtro de inventario ni de OU.
        // Una Cuenta encontrada fuera del filtro sigue existiendo y no acredita ausencia.
        var request = new SearchRequest(namingContext, identityFilter, SearchScope.Subtree,
            "objectSid", "objectGUID") { SizeLimit = 2 };
        var response = (SearchResponse)connection.SendRequest(request);
        if (!CanConfirmActiveDirectoryAccountAbsence(link,
            ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope, namingContext,
            response.ResultCode == ResultCode.Success, response.Entries.Count, response.References.Count)) return null;
        return new CertificationExternalAccountAbsence(account.Id, account.PersonId, account.Username,
            link.ExternalAccountId!, link.ExternalAccountIdType!, link.ExternalScope ?? string.Empty,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(new
            {
                executor = "ActiveDirectory", matchCount = 0, lookup = "ExternalAccountId",
                namingContext, link.ExternalAccountId, inventoryFilterApplied = false
            }));
    }

    internal static bool CanConfirmActiveDirectoryAccountAbsence(AccountTechnicalConnection link,
        string currentScope, string namingContext, bool searchSucceeded, int matchCount, int referralCount)
    {
        if (!searchSucceeded || matchCount != 0 || referralCount != 0
            || string.IsNullOrWhiteSpace(namingContext) || string.IsNullOrWhiteSpace(link.ExternalAccountId)
            || link.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Verified
            || AccountIdentityContinuity.RequiresRevalidation(link, currentScope)) return false;
        try
        {
            using var prior = JsonDocument.Parse(link.ResolutionEvidenceJson);
            return prior.RootElement.ValueKind == JsonValueKind.Object
                && prior.RootElement.TryGetProperty("distinguishedName", out var dn)
                && dn.ValueKind == JsonValueKind.String
                && dn.GetString()?.EndsWith("," + namingContext, StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (JsonException) { return false; }
    }

    internal static string ComposeActiveDirectoryTargetFilter(string baseFilter, IEnumerable<string> sids)
    {
        return $"(&{baseFilter}(|{string.Concat(sids.Select(sid => BuildActiveDirectoryStableFilter(sid, "SID")))}))";
    }

    internal static string BuildActiveDirectoryStableFilter(string identifier, string type)
    {
        byte[] bytes;
        if (type.Contains("SID", StringComparison.OrdinalIgnoreCase))
        {
            var components = identifier.Split('-');
            if (components.Length < 4 || components.Length > 258
                || !string.Equals(components[0], "S", StringComparison.OrdinalIgnoreCase)
                || components.Skip(1).Any(component => component.Length == 0 || component.Any(character => !char.IsAsciiDigit(character)))
                || !byte.TryParse(components[1], out var revision)
                || !ulong.TryParse(components[2], out var authority)
                || authority > 0xFFFFFFFFFFFF
                || components.Length - 3 > byte.MaxValue)
            {
                throw new InvalidOperationException("La identidad externa AD no tiene un SID válido.");
            }
            bytes = new byte[8 + 4 * (components.Length - 3)];
            bytes[0] = revision;
            bytes[1] = (byte)(components.Length - 3);
            for (var index = 0; index < 6; index++)
            {
                bytes[2 + index] = (byte)(authority >> (8 * (5 - index)));
            }
            for (var index = 3; index < components.Length; index++)
            {
                if (!uint.TryParse(components[index], out var subAuthority))
                {
                    throw new InvalidOperationException("La identidad externa AD no tiene un SID válido.");
                }
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8 + 4 * (index - 3)), subAuthority);
            }
            return $"(objectSid={string.Concat(bytes.Select(x => $"\\{x:X2}"))})";
        }
        if (type.Contains("GUID", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(identifier, out var guid))
        {
            bytes = guid.ToByteArray();
            return $"(objectGUID={string.Concat(bytes.Select(x => $"\\{x:X2}"))})";
        }
        throw new InvalidOperationException("La identidad externa AD no tiene un SID o GUID válido.");
    }

    internal static string EscapeLdapFilterValue(string value)
    {
        return value.Replace("\\", "\\5c", StringComparison.Ordinal)
            .Replace("*", "\\2a", StringComparison.Ordinal)
            .Replace("(", "\\28", StringComparison.Ordinal)
            .Replace(")", "\\29", StringComparison.Ordinal)
            .Replace("\0", "\\00", StringComparison.Ordinal);
    }

    private static TechnicalRole? ResolveActiveDirectoryRole(
        string externalGroup,
        string commonName,
        IReadOnlyList<TechnicalRole> roles,
        IReadOnlyList<TechnicalAccessResource> resources
    )
    {
        var resourcesById = resources.ToDictionary(x => x.Id);
        var physicalRoles = roles.Where(role =>
            TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
                == TechnicalRoleMaterializationModes.PlatformEntitlement
            && role.TechnicalAccessResourceId.HasValue);
        var candidates = physicalRoles.Where(role =>
                  resourcesById.TryGetValue(role.TechnicalAccessResourceId!.Value, out var resource)
                  && MatchesActiveDirectoryRoleIdentity(resource, externalGroup, commonName))
            .DistinctBy(x => x.Id)
            .ToArray();
        return candidates.Length switch
        {
            0 => null,
            1 => candidates[0],
            _ => throw new InvalidOperationException(
                $"El acceso de Active Directory {externalGroup} coincide con más de un Rol Técnico.")
        };
    }

    private static bool MatchesActiveDirectoryRoleIdentity(
        TechnicalAccessResource resource,
        string externalGroup,
        string commonName
    )
    {
        var externalValues = new[]
        {
            externalGroup,
            commonName
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(NormalizeExternalRoleIdentifier).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new[]
            {
                resource.ExternalReference,
                resource.ResolvedExternalReference,
                resource.ResourcePath,
                resource.ResolvedResourcePath
            }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => NormalizeExternalRoleIdentifier(x!))
            .Any(externalValues.Contains);
    }

    private static string NormalizeExternalRoleIdentifier(
        string value
    )
    {
        return value.Trim()
            .Replace("AD:GROUPS:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("AD:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadConfigurationAsync(
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (json, isConnector) in new[] { (connector.TechnicalConnection.ConfigurationJson, false), (connector.OperationalConfigurationJson, true) })
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }
            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (isConnector && OdbcConnectorTransport.IsConnectionProperty(connector.TechnicalConnection.Type, property.Name)) continue;
                        values[property.Name] = property.Value.ValueKind == JsonValueKind.String
                            ? property.Value.GetString() ?? string.Empty
                            : property.Value.GetRawText();
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"La configuración JSON del conector {connector.Code} no es válida.", ex);
            }
        }

        var rows = await _db.TechnicalConnectionParameters.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            values[row.Key] = row.IsSensitive ? _secrets.Unprotect(row.Value) : row.Value;
        }
        values.TryAdd("accountSource", "Native");
        ConnectorLdapSearchConfiguration.Apply(connector, values);
        return values;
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

    private async Task UpsertObservedRoleAsync(
        long accountId,
        long roleId,
        string source,
        DateTimeOffset observationStartedAt,
        CancellationToken cancellationToken
    )
    {
        await _assignmentState.RecordObservedRoleAsync(
            accountId,
            roleId,
            TechnicalAccessAssignmentSourceContext.Observation(
                TechnicalAccessAssignmentSourceTypes.Connector,
                source,
                source,
                "Membresía observada por sincronización del Conector."),
            cancellationToken,
            observationStartedAt);
    }

    private async Task UpsertObservedPermissionAsync(
        long accountId,
        long permissionId,
        string source,
        DateTimeOffset observationStartedAt,
        CancellationToken cancellationToken
    )
    {
        await _assignmentState.RecordObservedPermissionAsync(
            accountId,
            permissionId,
            TechnicalAccessAssignmentSourceContext.Observation(
                TechnicalAccessAssignmentSourceTypes.Connector,
                source,
                source,
                "Asignación observada por sincronización del Conector."),
            cancellationToken,
            observationStartedAt);
    }

    private async Task RetireMissingObservedAssignmentsAsync(
        long technicalPlatformId,
        string source,
        IReadOnlySet<string> currentKeys,
        DateTimeOffset observationStartedAt,
        CancellationToken cancellationToken,
        IReadOnlySet<long>? scopedAccountIds = null
    )
    {
        await _assignmentState.RetireMissingConnectorObservationsAsync(
            technicalPlatformId,
            source,
            currentKeys,
            cancellationToken,
            scopedAccountIds,
            observationStartedAt);
    }

    internal static HashSet<long> CompleteCapturedAccountIds(
        IReadOnlySet<long> capturedAccountIds,
        IReadOnlySet<long> incompleteAccountIds,
        int rowsRead,
        int maximumRows,
        IReadOnlySet<long>? scopedAccountIds)
    {
        return rowsRead >= maximumRows
            ? new HashSet<long>()
            : capturedAccountIds.Where(id => !incompleteAccountIds.Contains(id)
                && (scopedAccountIds is null || scopedAccountIds.Contains(id))).ToHashSet();
    }

    private bool AddDetectedTechnicalAccess(
        long runId,
        Account account,
        TechnicalPermission permission,
        string source,
        ISet<string>? seen = null,
        string? evidence = null,
        string? externalAccessId = null,
        string? technicalAccessCode = null,
        string? technicalAccessName = null
    )
    {
        var externalId = externalAccessId?.Trim() ?? permission.Code;
        var key = externalAccessId is null
            ? $"P|{account.Id}|{permission.Id}"
            : $"X|{account.Id}|{permission.BusinessApplicationId}|{externalId}";
        if (seen is not null && !seen.Add(key))
        {
            return false;
        }
        _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
        {
            ConnectorRunId = runId,
            PersonId = account.PersonId,
            AccountId = account.Id,
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = permission.BusinessApplicationId,
            TechnicalPermissionId = permission.Id,
            ExternalTechnicalAccessId = externalId,
            TechnicalAccessCode = technicalAccessCode?.Trim() ?? permission.Code,
            TechnicalAccessName = technicalAccessName?.Trim() ?? permission.Name,
            Source = source,
            RawJson = JsonSerializer.Serialize(new { evidence, permission = permission.Code, source })
        });
        return true;
    }

    private bool AddDetectedTechnicalAccess(
        long runId,
        Account account,
        TechnicalRole role,
        string source,
        ISet<string>? seen = null,
        string? evidence = null,
        string? externalAccessId = null,
        string? technicalAccessCode = null,
        string? technicalAccessName = null
    )
    {
        var externalId = externalAccessId?.Trim() ?? role.Code;
        var key = externalAccessId is null
            ? $"R|{account.Id}|{role.Id}"
            : $"X|{account.Id}|{role.BusinessApplicationId}|{externalId}";
        if (seen is not null && !seen.Add(key))
        {
            return false;
        }
        _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
        {
            ConnectorRunId = runId,
            PersonId = account.PersonId,
            AccountId = account.Id,
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = role.BusinessApplicationId,
            TechnicalRoleId = role.Id,
            ExternalTechnicalAccessId = externalId,
            TechnicalAccessCode = technicalAccessCode?.Trim() ?? role.Code,
            TechnicalAccessName = technicalAccessName?.Trim() ?? role.Name,
            Source = source,
            RawJson = JsonSerializer.Serialize(new { evidence, role = role.Code, source })
        });
        return true;
    }

    private bool AddUnmappedDetectedTechnicalAccess(
        long runId,
        Account account,
        long? businessApplicationId,
        string externalAccessId,
        string technicalAccessCode,
        string technicalAccessName,
        string source,
        ISet<string>? seen = null,
        string? evidence = null
    )
    {
        var key = $"X|{account.Id}|{businessApplicationId}|{externalAccessId.Trim()}";
        if (seen is not null && !seen.Add(key))
        {
            return false;
        }
        _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess
        {
            ConnectorRunId = runId,
            PersonId = account.PersonId,
            AccountId = account.Id,
            TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = businessApplicationId,
            ExternalTechnicalAccessId = externalAccessId.Trim(),
            TechnicalAccessCode = technicalAccessCode.Trim(),
            TechnicalAccessName = technicalAccessName.Trim(),
            Source = source,
            RawJson = evidence ?? "{}"
        });
        return true;
    }

    private void AddSnapshot(
        long runId,
        string sourceType,
        object content,
        int recordCount
    )
    {
        var json = JsonSerializer.Serialize(content);
        _db.ConnectorRawSnapshots.Add(new ConnectorRawSnapshot
        {
            ConnectorRunId = runId,
            SourceType = sourceType,
            ContentJson = json,
            Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant(),
            RecordCount = recordCount
        });
    }

    private async Task LogAsync(
        long runId,
        string level,
        string message,
        object details,
        CancellationToken cancellationToken
    )
    {
        _db.ConnectorRunLogs.Add(new ConnectorRunLog
        {
            ConnectorRunId = runId,
            Timestamp = DateTimeOffset.UtcNow,
            Level = level,
            Message = message,
            DetailsJson = JsonSerializer.Serialize(details)
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    internal static bool IsVerifiedUnlinkedTarget(Account account, Person? person, string externalEmployeeNumber)
    {
        return account.PersonId.HasValue
               && person?.Id == account.PersonId.Value
               && !string.IsNullOrWhiteSpace(externalEmployeeNumber)
               && string.Equals(person.EmployeeNumber, externalEmployeeNumber, StringComparison.OrdinalIgnoreCase);
    }

    internal async Task<IReadOnlyDictionary<string, Person>> ResolveSqlAccountOwnersAsync(
        Connector connector,
        IReadOnlyList<ExternalSqlAccessObservation> observations,
        IReadOnlyList<Person> persons,
        CancellationToken cancellationToken)
    {
        var owners = new Dictionary<string, Person>(StringComparer.Ordinal);
        if (_accountPolicies is null || observations.Count == 0) return owners;
        var policy = await _accountPolicies.ReadAsync(connector.PublicId, cancellationToken);
        if (policy.Policy is null) return owners;
        if (policy.RequiredVariables.Contains("EmployeeNumber", StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("La política de nombres del Conector SQL no puede usar EmployeeNumber para atribuir Cuentas.");

        var inputs = await new AccountDiscoveryInputReader(_db).ReadAsync(policy.Policy, cancellationToken);
        var selectedPeople = inputs.Select(x => x.PersonId).ToHashSet();
        if (selectedPeople.Count == 0) return owners;
        var observedIdentities = observations.Select(observation => new EnumeratedAccountIdentity(
                string.IsNullOrWhiteSpace(observation.ExternalAccountId) ? observation.UserName : observation.ExternalAccountId,
                observation.UserName))
            .ToArray();
        if (observedIdentities.GroupBy(identity => identity.ExternalId, StringComparer.Ordinal)
            .Any(group => group.Select(identity => identity.Name).Distinct(StringComparer.Ordinal).Skip(1).Any()))
            throw new InvalidOperationException("El inventario SQL devolvió nombres distintos para el mismo identificador externo de Cuenta.");
        var identities = observedIdentities
            .DistinctBy(identity => identity.ExternalId, StringComparer.Ordinal)
            .ToArray();

        async IAsyncEnumerable<EnumeratedAccountIdentity> Enumerate()
        {
            foreach (var identity in identities)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return identity;
            }
            await Task.CompletedTask;
        }

        var comparison = await _accountComparison.CompareAsync(
            Enumerate(), inputs, selectedPeople, cancellationToken);
        if (!comparison.EnumerationComplete || comparison.Error is not null || comparison.PersonErrors.Count > 0)
            throw new InvalidOperationException("No se pudo evaluar por completo la política de nombres del Conector SQL; no se atribuyeron Cuentas.");
        var peopleByPublicId = persons.ToDictionary(x => x.PublicId);
        foreach (var match in comparison.Matches.Where(x => x.Status == "Unique" && x.PersonId.HasValue))
            if (peopleByPublicId.TryGetValue(match.PersonId!.Value, out var person))
                owners.Add(match.Identity.ExternalId, person);
        return owners;
    }

    private static Person? ResolvePerson(
        IEnumerable<Person> persons,
        string? employeeNumber,
        params string?[] identities
    )
    {
        if (!string.IsNullOrWhiteSpace(employeeNumber))
        {
            var match = persons.FirstOrDefault(x => string.Equals(x.EmployeeNumber, employeeNumber, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }
        foreach (var identity in identities.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var normalized = identity!.Trim();
            var user = normalized.Contains('@') ? normalized[..normalized.IndexOf('@')] : normalized.Contains('\\') ? normalized[(normalized.LastIndexOf('\\') + 1)..] : normalized;
            var match = persons.FirstOrDefault(x => string.Equals(x.Email, normalized, StringComparison.OrdinalIgnoreCase)
                                                   || string.Equals(x.Email.Split('@')[0], user, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }
        return null;
    }

    private static bool IsTestDataConnector(
        Connector connector,
        IReadOnlyDictionary<string, string> config
    )
    {
        // Una bandera de fixture no acredita conexión ni observación real de roles SAP.
        if (SapRoleConnectionConfiguration.AppliesTo(connector.TechnicalConnection.Type)) return false;
        var mode = First(config, "mode", "captureMode") ?? string.Empty;
        return mode.Equals("TestData", StringComparison.OrdinalIgnoreCase)
               || mode.Equals("InternalSnapshot", StringComparison.OrdinalIgnoreCase)
               || ReadBool(config, false, "testData", "isTestData");
    }

    private static bool IsSqlConnector(
        Connector connector
    )
    {
        return connector.TechnicalConnection.Type is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericDatabase
            or TechnicalConnectionTypes.GenericOdbc;
    }

    private static bool IsActiveDirectoryConnector(
        Connector connector
    )
    {
        return connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap;
    }

    private async Task<bool> LinkCapturedPersonAsync(Account account, Person? person, CancellationToken cancellationToken)
    {
        if (person is null || account.PersonId == person.Id) return true;
        if (_accountIdentity is null)
            throw new InvalidOperationException("No está disponible el servicio de titularidad para vincular la Cuenta capturada.");
        var reason = $"SATAxis vinculó la Cuenta observada {account.Username} a la Identidad {person.EmployeeNumber} durante la captura de identidad externa en la Plataforma Técnica {account.TechnicalPlatformId}.";
        var result = await _accountIdentity.LinkPersonAsync(account.PublicId, person.PublicId, cancellationToken,
            account.RowVersion, reason);
        if (result.Status != OperationStatus.Success)
            throw new InvalidOperationException($"No se pudo vincular la Cuenta {account.Username}: {result.Error}");
        return account.PersonId == person.Id;
    }

    private static string NormalizeStatus(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) || value.Equals("Enabled", StringComparison.OrdinalIgnoreCase) || value.Equals("Activo", StringComparison.OrdinalIgnoreCase)
            ? "Active" : value.Trim();
    }

    private static string Normalize(
        string? value,
        int maxLength,
        string fallback
    )
    {
        var result = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return result.Length <= maxLength ? result : result[..maxLength];
    }

    private static ConnectorRunSummaryDto ToSummary(
        ConnectorRun run
    )
    {
        return new(run.PublicId, run.RunNumber, run.Status, run.RecordsRead, run.RecordsNormalized, run.ErrorCount, run.WarningCount, run.Summary);
    }

    private static IReadOnlyDictionary<string, object?> EmptyDetails()
    {
        return new Dictionary<string, object?>();
    }

    private static IReadOnlyDictionary<string, object?> Details(
        Connector connector,
        IReadOnlyDictionary<string, string> configuration,
        params (string Key, object? Value)[] extras
    )
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["connector"] = connector.Code,
            ["type"] = connector.TechnicalConnection.Type,
            ["mode"] = First(configuration, "mode", "captureMode") ?? "Production",
            ["readOnly"] = connector.ReadOnlyMode
        };
        foreach (var extra in extras)
        {
            result[extra.Key] = extra.Value;
        }
        return result;
    }

    private static Dictionary<string, object?> ToObjectDictionary(
        IReadOnlyDictionary<string, string> configuration
    )
    {
        return configuration.ToDictionary(x => x.Key, x => (object?)x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static string? First(
        IReadOnlyDictionary<string, string> values,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return TrimJsonString(value);
            }
        }
        return null;
    }

    internal static string ResolveActiveDirectoryUserFilter(
        IReadOnlyDictionary<string, string> configuration
    )
    {
        return ConnectorLdapSearchConfiguration.UserFilter;
    }

    private static int ReadInt(
        IReadOnlyDictionary<string, string> values,
        int fallback,
        params string[] keys
    )
    {
        return int.TryParse(First(values, keys), out var result) ? result : fallback;
    }

    private static bool ReadBool(
        IReadOnlyDictionary<string, string> values,
        bool fallback,
        params string[] keys
    )
    {
        var raw = First(values, keys);
        if (raw is null)
        {
            return fallback;
        }
        if (bool.TryParse(raw, out var result))
        {
            return result;
        }
        return raw.Equals("1", StringComparison.OrdinalIgnoreCase) || raw.Equals("yes", StringComparison.OrdinalIgnoreCase) || raw.Equals("si", StringComparison.OrdinalIgnoreCase);
    }

    private static string TrimJsonString(
        string value
    )
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            try { return JsonSerializer.Deserialize<string>(trimmed) ?? string.Empty; }
            catch { return trimmed.Trim('"'); }
        }
        return trimmed;
    }

    private static string SanitizeError(
        string message
    )
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "La captura no pudo completarse.";
        }
        var sanitized = message.Replace("Password", "Credential", StringComparison.OrdinalIgnoreCase);
        return sanitized.Length <= 700 ? sanitized : sanitized[..700];
    }

    private static string? Attribute(
        SearchResultEntry entry,
        string name
    )
    {
        return entry.Attributes.Contains(name) && entry.Attributes[name].Count > 0 ? entry.Attributes[name][0]?.ToString() : null;
    }

    private static IReadOnlyList<string> AttributeValues(
        SearchResultEntry entry,
        string name
    )
    {
        return entry.Attributes.Contains(name)
            ? entry.Attributes[name].GetValues(typeof(string)).Cast<string>().Where(x => !string.IsNullOrWhiteSpace(x)).ToList()
            : Array.Empty<string>();
    }

    internal static (IReadOnlyList<string> Values, bool Complete) ReadActiveDirectoryGroups(
        IReadOnlyDictionary<string, IReadOnlyList<string>> attributes,
        string groupAttribute)
    {
        var selected = attributes.Where(pair => IsDirectoryGroupAttribute(pair.Key, groupAttribute)).ToArray();
        // Un rango prueba las membresías recibidas, pero no las que faltan en ese fragmento.
        // Ni siquiera un fragmento final acredita que se recibieron los anteriores.
        return (selected.SelectMany(pair => pair.Value).Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            selected.All(pair => string.Equals(pair.Key, groupAttribute, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsDirectoryGroupAttribute(string name, string groupAttribute) =>
        string.Equals(name, groupAttribute, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(groupAttribute + ";range=", StringComparison.OrdinalIgnoreCase);

    private static string GuidAttribute(
        SearchResultEntry entry,
        string name
    )
    {
        return entry.Attributes.Contains(name) && entry.Attributes[name].Count > 0 && entry.Attributes[name][0] is byte[] bytes && bytes.Length == 16
            ? new Guid(bytes).ToString("D") : string.Empty;
    }

    private static string SidAttribute(
        SearchResultEntry entry,
        string name
    )
    {
        if (!entry.Attributes.Contains(name) || entry.Attributes[name].Count == 0 || entry.Attributes[name][0] is not byte[] bytes)
        {
            return string.Empty;
        }
#pragma warning disable CA1416
        try { return new System.Security.Principal.SecurityIdentifier(bytes, 0).Value; }
        catch { return string.Empty; }
#pragma warning restore CA1416
    }

    private static bool IsDisabled(
        SearchResultEntry entry
    )
    {
        return int.TryParse(Attribute(entry, "userAccountControl"), out var flags) && (flags & 2) == 2;
    }

    private static string ExtractCommonName(
        string distinguishedName
    )
    {
        if (string.IsNullOrWhiteSpace(distinguishedName))
        {
            return string.Empty;
        }
        var first = distinguishedName.Split(',')[0];
        return first.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) ? first[3..].Replace("\\,", ",", StringComparison.Ordinal) : first;
    }

    private sealed record CaptureWarning(string Code, string Message);

    private sealed record CaptureResult(
        int RecordsRead,
        int RecordsNormalized,
        string Message,
        IReadOnlyList<CaptureWarning> Warnings,
        int IdentityCount = 0,
        int AccountCount = 0,
        int AssignmentCount = 0,
        int TechnicalAccessCount = 0
    );
    private sealed record AdRow(
        string UserName,
        string EmployeeNumber,
        string DisplayName,
        string Email,
        string DistinguishedName,
        string ObjectId,
        string SecurityIdentifier,
        bool Disabled,
        string PrimaryGroupSid,
        (IReadOnlyList<string> Values, bool Complete) GroupObservation
    )
    {
        public IReadOnlyList<string> Groups => GroupObservation.Values;
        public bool GroupsComplete => GroupObservation.Complete;
    }
}
