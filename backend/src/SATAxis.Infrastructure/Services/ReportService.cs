using SATAxis.Application.Auth;

using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Agile;
using SATAxis.Application.Auditing;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService : IReportService, IReportViewService
{
    private readonly SataxisDbContext _db;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IAuditWriter? _audit;
    private readonly ICurrentSysUserService? _reportActor;
    private readonly IExternalDirectoryAuthorizationReader? _directoryAuthorization;
    private readonly IExecutionQueueService? _queue;
    private readonly IReportArtifactStore? _artifactStore;
    private readonly IHtmlReportPdfRenderer? _htmlPdfRenderer;
    private readonly ICrudService<Person>? _personCrud;
    private readonly IPersonPublicBoundaryService? _personBoundary;
    private readonly IBusinessApplicationManagementService? _businessApplicationManagement;
    private readonly IAgileEnterpriseService? _agileEnterprise;
    private readonly ReportValuePresenter _valuePresenter;
    private readonly ILogger<ReportService>? _logger;
    private TimeZoneInfo? _reportTimeZone;
    private static readonly JsonSerializerOptions CertificationReportJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly JsonSerializerOptions ReportRowMetadataJsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null) => Task.CompletedTask;
    }

    private static readonly IReadOnlyDictionary<string, string[]> ReportFilterColumnAliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["usuario"] = new[] { "usuario" },
        ["resultado"] = new[] { "resultado" },
        ["modulo"] = new[] { "modulo" },
        ["tipoCarga"] = new[] { "tipo_carga" },
        ["estado"] = new[] { "estado" },
        ["severidad"] = new[] { "severidad" },
        ["puesto"] = new[] { "puesto", "puesto_laboral", "posicion_principal", "posiciones_laborales", "puesto_rol_laboral", "rol_laboral", "roles_laborales" },
        ["unidad_organizativa"] = new[] { "unidad_organizativa" },
        ["sucursal"] = new[] { "sucursal" },
        ["persona"] = new[] { "persona", "legajo", "email", "cuenta" },
        ["plataforma_tecnica"] = new[] { "plataforma_tecnica" },
        ["aplicacion"] = new[] { "aplicacion" },
        ["applicationId"] = new[] { "__application_ids" },
        ["campaign"] = new[] { "campaña" },
        ["run"] = new[] { "run_id" },
        ["solicitante"] = new[] { "solicitante", "nombre_solicitante", "email_solicitante", "solicitante_id" },
        ["decisor"] = new[] { "decisor", "nombre_decisor", "email_decisor", "decisor_id" },
        ["designado"] = new[] { "designado", "designado_id" }
    };

    public ReportService(
        SataxisDbContext db,
        ISystemTimeZoneProvider? systemTimeZone = null,
        IAccessChangeTaskApplicationService? tasks = null,
        IAuditWriter? audit = null,
        ICurrentSysUserService? currentSysUser = null,
        IExternalDirectoryAuthorizationReader? directoryAuthorization = null,
        IExecutionQueueService? queue = null,
        IReportArtifactStore? artifactStore = null,
        IHtmlReportPdfRenderer? htmlPdfRenderer = null,
        ILogger<ReportService>? logger = null,
        ICrudService<Person>? personCrud = null,
        IPersonPublicBoundaryService? personBoundary = null,
        IBusinessApplicationManagementService? businessApplicationManagement = null,
        IAgileEnterpriseService? agileEnterprise = null
    )
    {
        _db = db;
        _systemTimeZone = systemTimeZone ?? new SystemTimeZoneProvider(new EfApplicationDataSession(db));
        _tasks = tasks;
        _audit = audit;
        _reportActor = currentSysUser;
        _directoryAuthorization = directoryAuthorization;
        _queue = queue;
        _artifactStore = artifactStore;
        _htmlPdfRenderer = htmlPdfRenderer;
        _logger = logger;
        _personCrud = personCrud;
        _personBoundary = personBoundary;
        _businessApplicationManagement = businessApplicationManagement
            ?? new BusinessApplicationManagementService(db, audit ?? new NoOpAuditWriter(), tasks);
        _agileEnterprise = agileEnterprise;
        _valuePresenter = new ReportValuePresenter(logger);
    }

    public async Task<ReportDefinitionResponse> ToDefinitionResponseAsync(
        ReportDefinition definition,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToDefinitionResponsesAsync(new[] { definition }, cancellationToken)).Single();
    }

    public async Task<IReadOnlyList<ReportDefinitionResponse>> ToDefinitionResponsesAsync(
        IReadOnlyCollection<ReportDefinition> definitions,
        CancellationToken cancellationToken = default
    )
    {
        if (definitions.Count == 0)
        {
            return [];
        }

        var publicIds = definitions.ToDictionary(definition => definition.Id, definition => definition.PublicId);
        var operationsByDefinition = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ReportDefinitionEntityType,
            publicIds,
            cancellationToken);

        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(ReportDefinition),
            publicIds, operationsByDefinition, cancellationToken);
        return definitions.Select(definition =>
        {
            var operations = operationsByDefinition.GetValueOrDefault(definition.Id) ?? [];
            var deletion = operations.FirstOrDefault(IsActiveDefinitionDeletion);
            return new ReportDefinitionResponse(
                definition.PublicId,
                definition.Code,
                definition.Name,
                definition.Description,
                definition.Category,
                definition.DefaultFormat,
                definition.QueryType,
                definition.IsActive,
                definition.CreatedAt,
                definition.UpdatedAt,
                definition.DeletedAt,
                definition.IsDeleted,
                deletion is not null,
                deletion?.TaskId,
                operations,
                definition.RowVersion) { PendingOperations = pendingOperations.GetValueOrDefault(definition.Id) ?? [] };
        }).ToArray();
    }

    public Task<UseCaseResponse> DeleteDefinitionAsync(Guid id, CancellationToken cancellationToken = default, string? operationReason = null)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? DeleteLocalReportDefinitionAsync(id, operationReason, key, cancellationToken)
            : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(ReportDefinition), ExecutionOperationTypes.Delete)], false, ct);
            var definitionId = await _db.ReportDefinitions.IgnoreQueryFilters().Where(x => x.PublicId == id)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (definitionId.HasValue) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(ReportDefinition), definitionId.Value, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonRequirements.EffectiveMode);
            var mode = await RequireLifecycleTasks().ResolveActionExecutionModeAsync(nameof(ReportDefinition), ExecutionOperationTypes.Delete, ct);
            return mode == ActionExecutionModes.Immediate
                ? await ApplyDeleteDefinitionAsync(id, null, null, ct, reason,
                    reasonRequirements.EffectiveMode == OperationReasonMode.Required)
                : await PrepareGovernedDefinitionDeleteAsync(id, reason, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> ApplyDeleteDefinitionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteDefinitionAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateDefinitionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.ReportDefinitions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }

        var taskId = await PendingDefinitionDeletionTaskIdAsync(internalId.Value, cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
                deletionTaskId = taskId,
                message = "La definición de reporte tiene una eliminación pendiente y no puede modificarse ni ejecutarse."
            })
            : null;
    }

    public async Task DecorateDefinitionDeletionStateAsync(
        IReadOnlyCollection<ReportDefinition> definitions,
        CancellationToken cancellationToken = default
    )
    {
        if (definitions.Count == 0)
        {
            return;
        }

        var publicIds = definitions.ToDictionary(definition => definition.Id, definition => definition.PublicId);
        var operationsByDefinition = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.ReportDefinitionEntityType,
            publicIds,
            cancellationToken);

        foreach (var definition in definitions)
        {
            var deletion = (operationsByDefinition.GetValueOrDefault(definition.Id) ?? [])
                .FirstOrDefault(IsActiveDefinitionDeletion);
            definition.DeletionPending = deletion is not null;
            definition.DeletionTaskId = deletion?.TaskId;
        }
    }

    public async Task<IReadOnlyList<ReportDefinitionResponse>> GetDefinitionsAsync(
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken = default
    )
    {
        // La pantalla consulta los overrides de sus plantillas conocidas, no
        // el catálogo completo de definiciones personalizadas.
        if (codes is null || codes.Count is < 1 or > 100)
            throw new ArgumentException("Debe indicar entre uno y cien códigos de reporte.");
        if (codes.Any(code => string.IsNullOrWhiteSpace(code) || code.Trim().Length > 450))
            throw new ArgumentException("Cada código de reporte debe contener entre uno y 450 caracteres.");
        var requestedCodes = codes.Select(code => code.Trim().ToUpperInvariant()).Distinct()
            .Where(code => !ReportSourcePermissions.IsUnavailable(code)).ToArray();
        if (_reportActor is not null)
        {
            var grants = (await new ResourcePermissionEvaluator(_db, _reportActor).ReadCurrentAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);
            requestedCodes = requestedCodes.Where(code => ReportSourcePermissions.ReadByCode.TryGetValue(code, out var keys)
                && keys.All(grants.Contains)).ToArray();
        }
        using var budget = ReportReadBudget.Begin();
        var definitions = await _db.ReportDefinitions.AsNoTracking().IgnoreQueryFilters()
            .Where(definition => requestedCodes.Contains(definition.Code.ToUpper()))
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Take(requestedCodes.Length + 1)
            .ToListAsync(cancellationToken);
        if (definitions.Count > requestedCodes.Length)
            throw new InvalidOperationException("Existen códigos de reporte duplicados en las definiciones solicitadas.");
        return await ToDefinitionResponsesAsync(definitions, cancellationToken);
    }

    private static bool IsActiveDefinitionDeletion(GovernedOperationSummaryDto operation)
    {
        return operation.OperationType == ExecutionOperationTypes.Delete
            && (operation.BlocksEntityOperations);
    }

    public Task<ReportPageDto> QueryAsync(
        ReportQueryRequest request,
        CancellationToken cancellationToken = default
    ) => QueryForActorAsync(request, _reportActor?.SysUserPublicId, cancellationToken);

    private async Task<ReportPageDto> QueryForActorAsync(ReportQueryRequest request, Guid? actorId, CancellationToken cancellationToken)
    {
        _reportTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var filters = ParseReportFilters(request.FiltersJson);
        var effectiveCode = EffectiveReportCode(request.ReportCode, filters);
        if (_reportActor is not null || actorId.HasValue)
            await RequireSourceReportPermissionAsync(effectiveCode, actorId, cancellationToken, filters: filters);
        await EnsureDefinitionExecutableAsync(request.ReportCode, effectiveCode, cancellationToken);
        RequireBoundedSqlSource(effectiveCode);

        if (filters.TryGetValue("reportTimeZone", out var requestedZone) && !string.IsNullOrWhiteSpace(requestedZone))
        {
            try { _reportTimeZone = TimeZoneInfo.FindSystemTimeZoneById(requestedZone.Trim()); }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            { throw new ArgumentException("La zona horaria del reporte no es válida.", exception); }
        }

        var normalizedFilters = new Dictionary<string, string>(filters, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(request.SortBy))
        {
            normalizedFilters["sortBy"] = request.SortBy.Trim();
            normalizedFilters["sortDir"] = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
        }

        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var effectiveDateFrom = request.DateFrom;
        var effectiveDateTo = EndOfDayIfDateOnly(request.DateTo);
        if (HasSqlProjection(effectiveCode))
        {
            ValidateScopedReportFilters(effectiveCode.ToUpperInvariant(), normalizedFilters);
            return await QueryProjectionAsync(request, effectiveCode, normalizedFilters, effectiveDateFrom, effectiveDateTo, cancellationToken);
        }
        List<Dictionary<string, string>> rows;
        int total;
        int page;
        IReadOnlyDictionary<string, string> kpis;
        var isBoundedList = IsBoundedList(effectiveCode);
        var rowsAreAlreadyPaged = isBoundedList || effectiveCode.Equals("PLATFORM_CHANGE_EVIDENCE", StringComparison.OrdinalIgnoreCase);
        if (isBoundedList)
        {
            var listPage = _db.Database.IsSqlServer()
                ? await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, ct => ReadListWindowAsync(effectiveCode, normalizedFilters, request.Page, pageSize, ct),
                    cancellationToken, IsolationLevel.Snapshot)
                : await ReadListWindowAsync(effectiveCode, normalizedFilters, request.Page, pageSize, cancellationToken);
            rows = listPage.Rows;
            total = listPage.Total;
            page = listPage.Page;
            kpis = listPage.Kpis ?? BoundedListKpis(total);
        }
        else if (rowsAreAlreadyPaged)
        {
            var platformPage = await QueryPlatformChangeEvidencePageAsync(
                normalizedFilters,
                effectiveDateFrom,
                effectiveDateTo,
                request.Page,
                pageSize,
                cancellationToken);
            rows = platformPage.Rows;
            total = platformPage.Total;
            page = platformPage.Page;
            kpis = platformPage.Kpis;
        }
        else
        {
            rows = await BuildReportRowsAsync(
                effectiveCode,
                normalizedFilters,
                effectiveDateFrom,
                effectiveDateTo,
                cancellationToken,
                int.MaxValue);
            total = rows.Count;
            var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
            page = Math.Clamp(request.Page, 1, pageCount);
            kpis = BuildReportKpis(effectiveCode, rows);
        }
        var selectedColumns = ResolveReportColumns(effectiveCode, rows, ReadSelectedColumns(filters));
        var availableColumns = ResolveAvailableReportColumns(effectiveCode, rows);
        var reportTimeZone = RequiredReportTimeZone();
        var presentationTimer = Stopwatch.StartNew();
        var pageRows = rowsAreAlreadyPaged
            ? rows
            : rows.Skip((page - 1) * pageSize).Take(pageSize);
        var presentationColumns = effectiveCode.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
            ? selectedColumns.Concat(["categoria", "codigo"]).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : selectedColumns;
        var items = pageRows
            .Select(row =>
            {
                var presented = new Dictionary<string, string>(
                    _valuePresenter.PresentRow(effectiveCode, row, presentationColumns, reportTimeZone),
                    StringComparer.OrdinalIgnoreCase);
                if (effectiveCode.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
                    && row.TryGetValue("__audit_detail", out var auditDetail))
                {
                    presented["__audit_detail"] = auditDetail;
                }
                return (IReadOnlyDictionary<string, string>)presented;
            })
            .ToList();
        presentationTimer.Stop();
        LogPresentationPerformance(effectiveCode, "PAGINADO", items.Count, selectedColumns.Count, presentationTimer.Elapsed);
        var title = filters.TryGetValue("customReportName", out var customTitle) && !string.IsNullOrWhiteSpace(customTitle)
            ? customTitle
            : TitleFromCode(effectiveCode);

        return new ReportPageDto(
            effectiveCode,
            title,
            DateTimeOffset.UtcNow,
            RequiredReportTimeZone().Id,
            effectiveDateFrom,
            effectiveDateTo,
            kpis,
            selectedColumns.Select(column => _valuePresenter.Column(effectiveCode, column)).ToList(),
            availableColumns.Select(column => _valuePresenter.Column(effectiveCode, column)).ToList(),
            items,
            total,
            page,
            pageSize,
            ReportExportCapacity.Evaluate(total, selectedColumns.Count));
    }

    public async Task<ReportExportResult> RequestExportAsync(
        ReportExportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.RequestId == Guid.Empty)
            throw new ArgumentException("La solicitud de exportación debe tener un identificador válido.");
        if (_queue is null)
            throw new InvalidOperationException("La cola de exportación de reportes no está disponible.");
        if (_reportActor?.SysUserPublicId is not Guid actorId)
            throw new UnauthorizedAccessException("No se identificó al usuario que solicita el reporte.");

        _reportTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var filters = ParseReportFilters(request.FiltersJson);
        var effectiveCode = EffectiveReportCode(request.ReportCode, filters);
        await RequireSourceReportPermissionAsync(effectiveCode, actorId, cancellationToken, export: true);
        ValidateScopedReportFilters(effectiveCode.ToUpperInvariant(), filters);
        var definition = await EnsureDefinitionExecutableAsync(request.ReportCode, effectiveCode, cancellationToken);
        RequireBoundedSqlSource(effectiveCode);
        if (effectiveCode.Equals(CertificationRunPdfDocument.ReportCode, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("El PDF de detalle se solicita desde la Ejecución de certificación.");
        var exportPurpose = ReportEmailPurpose(effectiveCode);
        var format = NormalizeReportFormat(request.Format);
        var effectiveDateTo = EndOfDayIfDateOnly(request.DateTo);

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var existing = await _db.ReportRuns.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.ExportRequestId == request.RequestId)
                .Select(x => new ReportRun
                {
                    Id = x.Id,
                    PublicId = x.PublicId,
                    ReportCode = x.ReportCode,
                    ExportPurpose = x.ExportPurpose,
                    Status = x.Status,
                    Format = x.Format,
                    ContentType = x.ContentType,
                    DateFrom = x.DateFrom,
                    DateTo = x.DateTo,
                    FiltersJson = x.FiltersJson,
                    Error = x.Error,
                    ExportRequestId = x.ExportRequestId,
                    ExportRequestedBySysUserPublicId = x.ExportRequestedBySysUserPublicId,
                    ExportQueueItemPublicId = x.ExportQueueItemPublicId
                })
                .SingleOrDefaultAsync(ct);
            if (existing is not null)
            {
                if (existing.ExportRequestedBySysUserPublicId != actorId
                    || existing.ExportQueueItemPublicId is not Guid
                    || !string.Equals(existing.ReportCode, effectiveCode, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(existing.ExportPurpose, exportPurpose, StringComparison.Ordinal)
                    || !string.Equals(existing.Format, format, StringComparison.OrdinalIgnoreCase)
                    || existing.DateFrom != request.DateFrom
                    || existing.DateTo != effectiveDateTo
                    || !string.Equals(existing.FiltersJson, request.FiltersJson, StringComparison.Ordinal))
                    throw new ArgumentException("El identificador de solicitud ya corresponde a otra exportación.");
                return await ReadExportResultAsync(existing, ct);
            }

            var count = await _db.ReportRuns.IgnoreQueryFilters().CountAsync(ct);
            var run = new ReportRun
            {
                RunNumber = OperationalNumberGenerator.CreateFromCount("RPT", count),
                ReportDefinitionId = definition?.Id,
                ReportCode = effectiveCode,
                Format = format,
                Status = "Pending",
                ExportPurpose = exportPurpose,
                DateFrom = request.DateFrom,
                DateTo = effectiveDateTo,
                FiltersJson = request.FiltersJson,
                ContentType = format == "PDF" ? "application/pdf" : ReportContentType(format),
                Content = string.Empty,
                Error = string.Empty,
                ExportRequestId = request.RequestId,
                ExportRequestedBySysUserPublicId = actorId
            };
            _db.ReportRuns.Add(run);
            await _db.SaveChangesAsync(ct);

            var queued = await _queue.EnqueueAsync(new EnqueueExecutionRequest(
                ExecutionQueueTypes.ReportGeneration,
                PayloadJson: JsonSerializer.Serialize(new
                {
                    reportId = run.PublicId,
                    reportCode = run.ReportCode
                }),
                EntityType: nameof(ReportRun),
                InternalEntityId: run.Id), ct);
            run.ExportQueueItemPublicId = queued.PublicId;
            await _db.SaveChangesAsync(ct);
            return new ReportExportResult(
                run.PublicId,
                queued.PublicId,
                run.Status,
                "La exportación fue enviada al Worker.",
                run.Format,
                run.ContentType);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<ReportExportResult?> FindExportAsync(
        Guid requestId,
        CancellationToken cancellationToken = default
    )
    {
        if (_queue is null || _reportActor?.SysUserPublicId is not Guid actorId) return null;
        async Task<ReportExportResult?> ReadAsync(CancellationToken ct)
        {
            var query = await CertificationPdfReportAccess.FilterAsync(
                _db.ReportRuns.AsNoTracking().IgnoreQueryFilters(), _db, _reportActor, ct, _directoryAuthorization);
            var report = await query
                .Where(x => x.ExportRequestId == requestId && x.ExportRequestedBySysUserPublicId == actorId)
                .Select(x => new ReportRun
                {
                    PublicId = x.PublicId,
                    Status = x.Status,
                    Format = x.Format,
                    ContentType = x.ContentType,
                    Error = x.Error,
                    ExportQueueItemPublicId = x.ExportQueueItemPublicId
                })
                .SingleOrDefaultAsync(ct);
            return report is null ? null : await ReadExportResultAsync(report, ct);
        }
        // El estado de archivo y tarea se leen en el mismo corte confirmado.
        // No se aplica esta excepción al registro, cancelación ni toma del trabajo.
        return _db.Database.IsSqlServer() && _db.Database.CurrentTransaction is null
            ? await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, ReadAsync, cancellationToken)
            : await ReadAsync(cancellationToken);
    }

    public async Task GenerateExportAsync(
        Guid reportId,
        Guid queueItemId,
        Func<CancellationToken, Task> ensureCanContinue,
        CancellationToken cancellationToken = default
    )
    {
        if (_artifactStore is null)
            throw new InvalidOperationException("El almacenamiento de exportaciones no está disponible.");
        _reportTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var report = _db.ReportRuns.Local.FirstOrDefault(x => x.PublicId == reportId)
            ?? await ReportRunMetadataQuery.Select(_db.ReportRuns.IgnoreQueryFilters())
                .SingleOrDefaultAsync(x => x.PublicId == reportId, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la exportación solicitada.");
        if (report.ExportQueueItemPublicId != queueItemId || report.ExportRequestId is null)
            throw new InvalidOperationException("El trabajo no corresponde a esta exportación.");
        if (report.Status == "Completed") return;
        if (report.Status == "Cancelled")
            throw new ReportExportControlException("La exportación fue cancelada.", true);
        if (_db.Entry(report).State == EntityState.Detached) _db.Attach(report);

        await ensureCanContinue(cancellationToken);
        report.Status = "Running";
        report.Error = string.Empty;
        report.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        string? producedArtifact = null;
        var published = false;
        try
        {
            var filters = ParseReportFilters(report.FiltersJson);
            report.ReportCode = EffectiveReportCode(report.ReportCode, filters);
            await RequireSourceReportPermissionAsync(report.ReportCode, report.ExportRequestedBySysUserPublicId,
                cancellationToken, export: true);
            RequireBoundedSqlSource(report.ReportCode);
            if (filters.TryGetValue("reportTimeZone", out var requestedZone) && !string.IsNullOrWhiteSpace(requestedZone))
                _reportTimeZone = TimeZoneInfo.FindSystemTimeZoneById(requestedZone.Trim());
            await ensureCanContinue(cancellationToken);
            var selectedColumns = ReadSelectedColumns(filters);
            var title = filters.TryGetValue("customReportName", out var customTitle) && !string.IsNullOrWhiteSpace(customTitle)
                ? customTitle
                : TitleFromCode(report.ReportCode);
            string artifact;
            if (HasSqlProjection(report.ReportCode))
            {
                artifact = await ExportProjectionAsync(report, title, filters, cancellationToken);
            }
            else if (IsBoundedList(report.ReportCode))
            {
                artifact = await ExportListReportAsync(report, title, filters, cancellationToken);
            }
            else if (report.ReportCode.Equals("PLATFORM_CHANGE_EVIDENCE", StringComparison.OrdinalIgnoreCase))
            {
                artifact = await ExportPlatformChangeEvidenceAsync(report, title, filters, cancellationToken);
            }
            else
            {
                var rows = await BuildReportRowsAsync(
                    report.ReportCode,
                    filters,
                    report.DateFrom,
                    report.DateTo,
                    cancellationToken,
                    int.MaxValue);
                await ensureCanContinue(cancellationToken);
                var exportColumns = ResolveReportColumns(report.ReportCode, rows, selectedColumns);
                ReportExportCapacity.EnsureAvailable(report.Format, rows.Count, exportColumns.Count);
                var content = BuildReportContent(
                    report.ReportCode,
                    title,
                    report.Format,
                    rows,
                    exportColumns,
                    BuildReportKpis(report.ReportCode, rows),
                    report.DateFrom,
                    report.DateTo);
                if (report.Format == "PDF")
                {
                    if (_htmlPdfRenderer is null)
                        throw new InvalidOperationException("El Worker no tiene disponible el motor de exportación PDF.");
                    var pdf = await _htmlPdfRenderer.RenderAsync(
                        content, SystemTimeZoneConversion.ToIanaId(RequiredReportTimeZone()), cancellationToken);
                    if (pdf.Length < 5 || !pdf.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
                        throw new InvalidOperationException("El motor no produjo un PDF válido.");
                    content = "base64:" + Convert.ToBase64String(pdf);
                    report.ContentType = "application/pdf";
                }
                await ensureCanContinue(cancellationToken);
                artifact = await _artifactStore.WriteAsync(report.PublicId, report.Format, content, cancellationToken);
            }
            producedArtifact = artifact;
            await ensureCanContinue(cancellationToken);
            await RequireSourceReportPermissionAsync(report.ReportCode, report.ExportRequestedBySysUserPublicId,
                cancellationToken, export: true);
            report.Content = artifact;
            report.Status = "Completed";
            report.CompletedAt = DateTimeOffset.UtcNow;
            report.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            published = true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // No publicar ni guardar un fallo con la versión de un intento retirado.
            // La cancelación u otro intento conserva su resultado autoritativo.
            throw;
        }
        catch (Exception exception)
        {
            var failure = exception;
            if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                // La detención del servicio permite continuar; una cancelación administrativa no.
                try { await ensureCanContinue(CancellationToken.None); }
                catch (ReportExportControlException control) { failure = control; }
            }
            var paused = failure is OperationCanceledException or ReportExportControlException { Cancelled: false };
            var cancelled = failure is ReportExportControlException { Cancelled: true };
            report.Status = paused ? "Pending" : cancelled ? "Cancelled" : "Failed";
            report.CompletedAt = paused ? null : DateTimeOffset.UtcNow;
            report.UpdatedAt = DateTimeOffset.UtcNow;
            var diagnostic = DescribeReportFailure(failure);
            report.Error = paused ? string.Empty : cancelled
                ? "[REPORT_EXPORT_CANCELLED] La exportación fue cancelada."
                : $"[{diagnostic.ErrorCode}] {diagnostic.Summary}";
            report.Content = string.Empty;
            await _db.SaveChangesAsync(CancellationToken.None);
            if (!ReferenceEquals(failure, exception)) throw failure;
            throw;
        }
        finally
        {
            if (!published && producedArtifact is not null)
                await DiscardUnpublishedArtifactAsync(report.PublicId, producedArtifact);
        }
    }

    private async Task<ReportExportResult> ReadExportResultAsync(
        ReportRun report,
        CancellationToken cancellationToken
    )
    {
        if (_queue is null || report.ExportQueueItemPublicId is not Guid queueId)
            throw new InvalidOperationException("La exportación no tiene un trabajo asociado.");
        // El polling sólo necesita el estado: no hidratar payloads, actores,
        // referencias ni contexto de una ficha operativa completa de Cola.
        var queueStatus = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.PublicId == queueId && !item.IsDeleted)
            .Select(item => item.Status).SingleOrDefaultAsync(cancellationToken);
        var status = queueStatus is "Failed" or "Cancelled" ? queueStatus : report.Status;
        var message = status switch
        {
            "Completed" => "El archivo está disponible para descargar.",
            "Failed" => string.IsNullOrWhiteSpace(report.Error)
                ? "La exportación no pudo completarse. Consulte el diagnóstico del trabajo."
                : report.Error,
            "Cancelled" => "La exportación fue cancelada.",
            "Running" => "El Worker está generando el archivo.",
            _ => "La exportación está esperando al Worker."
        };
        return new ReportExportResult(report.PublicId, queueId, status, message, report.Format, report.ContentType);
    }

    private async Task<ReportDefinition?> EnsureDefinitionExecutableAsync(
        string requestedCode,
        string effectiveCode,
        CancellationToken cancellationToken
    )
    {
        if (_reportActor is not null && (ReportSourcePermissions.IsUnavailable(effectiveCode)
            || ReportSourcePermissions.IsUnavailable(requestedCode)))
            throw new UnauthorizedAccessException("La fuente del reporte no está habilitada.");
        var definitions = await _db.ReportDefinitions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Code == effectiveCode || x.Code == requestedCode)
            .ToListAsync(cancellationToken);
        var definition = definitions.FirstOrDefault(x => string.Equals(x.Code, effectiveCode, StringComparison.OrdinalIgnoreCase))
            ?? definitions.FirstOrDefault(x => string.Equals(x.Code, requestedCode, StringComparison.OrdinalIgnoreCase));
        if (definition is null) return null;
        if (definition.IsDeleted)
            throw new ReportDefinitionExecutionBlockedException(
                "report-definition-deleted",
                "La definición de reporte fue eliminada y no admite nuevas ejecuciones.");
        if (definition.CreationPending || !definition.IsActive)
            throw new ReportDefinitionExecutionBlockedException(
                "report-definition-inactive",
                "La definición de reporte está inactiva y no admite nuevas ejecuciones.");
        var pendingTaskId = await PendingDefinitionDeletionTaskIdAsync(definition.Id, cancellationToken);
        if (pendingTaskId.HasValue)
            throw new ReportDefinitionExecutionBlockedException(
                "report-definition-delete-pending",
                "La definición de reporte tiene una eliminación pendiente y no admite nuevas ejecuciones.",
                pendingTaskId);
        return definition;
    }

    public async Task<ReportRunDto> GenerateAsync(
        GenerateReportRequest request,
        CancellationToken cancellationToken = default
    )
    {
        _reportTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        if (request.ReportCode == CertificationRunPdfDocument.ReportCode)
            throw new ArgumentException("El PDF de detalle se solicita desde la Ejecución de certificación.");
        var format = NormalizeReportFormat(request.Format);
        var filters = ParseReportFilters(request.FiltersJson);
        var effectiveCode = EffectiveReportCode(request.ReportCode, filters);
        if (ReportSourcePermissions.IsUnavailable(effectiveCode) || ReportSourcePermissions.IsUnavailable(request.ReportCode))
            throw new UnauthorizedAccessException("La fuente del reporte no está habilitada.");
        if (_reportActor is not null && !await IsAuthorizedReportServiceExecutionAsync(cancellationToken))
            await RequireSourceReportPermissionAsync(effectiveCode, _reportActor.SysUserPublicId, cancellationToken, export: true);
        ValidateScopedReportFilters(effectiveCode.ToUpperInvariant(), filters);
        var effectiveDateFrom = request.DateFrom;
        var effectiveDateTo = EndOfDayIfDateOnly(request.DateTo);
        var reportTitle = filters.TryGetValue("customReportName", out var customTitle) && !string.IsNullOrWhiteSpace(customTitle)
            ? customTitle
            : TitleFromCode(effectiveCode);

        // Se registra primero la ejecución para que un error también quede visible
        // en el historial y pueda abrirse como evidencia de soporte.
        var reportRun = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var count = await _db.ReportRuns.IgnoreQueryFilters().CountAsync(ct);
            var definitions = await _db.ReportDefinitions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Code == effectiveCode || x.Code == request.ReportCode)
                .ToListAsync(ct);
            var definition = definitions.FirstOrDefault(x => string.Equals(x.Code, effectiveCode, StringComparison.OrdinalIgnoreCase))
                ?? definitions.FirstOrDefault(x => string.Equals(x.Code, request.ReportCode, StringComparison.OrdinalIgnoreCase));
            if (definition is not null)
            {
                if (definition.IsDeleted)
                {
                    throw new ReportDefinitionExecutionBlockedException(
                        "report-definition-deleted",
                        "La definición de reporte fue eliminada y no admite nuevas ejecuciones.");
                }
                if (definition.CreationPending || !definition.IsActive)
                {
                    throw new ReportDefinitionExecutionBlockedException(
                        "report-definition-inactive",
                        "La definición de reporte está inactiva y no admite nuevas ejecuciones.");
                }
                var pendingTaskId = await PendingDefinitionDeletionTaskIdAsync(definition.Id, ct);
                if (pendingTaskId.HasValue)
                {
                    throw new ReportDefinitionExecutionBlockedException(
                        "report-definition-delete-pending",
                        "La definición de reporte tiene una eliminación pendiente y no admite nuevas ejecuciones.",
                        pendingTaskId);
                }
            }

            var run = new ReportRun
            {
                RunNumber = OperationalNumberGenerator.CreateFromCount("RPT", count),
                ReportDefinitionId = definition?.Id,
                ReportCode = effectiveCode,
                Format = format,
                Status = "Running",
                ExportPurpose = ReportEmailPurpose(effectiveCode),
                DateFrom = effectiveDateFrom,
                DateTo = effectiveDateTo,
                FiltersJson = request.FiltersJson,
                ContentType = ReportContentType(format),
                Content = string.Empty,
                Error = string.Empty
            };
            _db.ReportRuns.Add(run);
            if (NotificationExecutionScope.ExecutionId is { } emailExecutionId
                && await _db.ExecutionQueueItems.AnyAsync(x => x.PublicId == emailExecutionId && x.JobType == ExecutionQueueTypes.ScheduledJob, ct)
                && run.ExportPurpose == ReportExportPurposes.Report)
                run.ExportPurpose = ReportExportPurposes.ScheduledReport;
            else run.ExportRequestedBySysUserPublicId = _reportActor?.SysUserPublicId;
            await RegisteredRunNotice.StartReportAsync(_db, run, ct);
            await _db.SaveChangesAsync(ct);
            return run;
        }, cancellationToken, IsolationLevel.Serializable);

        try
        {
            if (filters.TryGetValue("reportTimeZone", out var requestedZone) && !string.IsNullOrWhiteSpace(requestedZone))
            {
                try { _reportTimeZone = TimeZoneInfo.FindSystemTimeZoneById(requestedZone.Trim()); }
                catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
                { throw new ArgumentException("La zona horaria del reporte no es válida.", exception); }
            }
            var capturedFilters = new Dictionary<string, string>(filters, StringComparer.OrdinalIgnoreCase) { ["reportTimeZone"] = RequiredReportTimeZone().Id };
            reportRun.FiltersJson = JsonSerializer.Serialize(capturedFilters);
            var selectedColumns = ReadSelectedColumns(filters);
            RequireBoundedSqlSource(effectiveCode);
            if (HasSqlProjection(effectiveCode))
            {
                if (format is "CSV" or "EXCEL")
                {
                    if (_artifactStore is null) throw new InvalidOperationException("El almacenamiento de reportes no está disponible.");
                    reportRun.Content = await ExportProjectionAsync(reportRun, reportTitle, filters, cancellationToken);
                }
                else
                {
                    var document = await ReadProjectionDocumentAsync(effectiveCode, format, filters, effectiveDateFrom, effectiveDateTo, cancellationToken);
                    reportRun.Content = BuildReportContent(effectiveCode, reportTitle, format, document.Rows, document.Columns,
                        document.Kpis, effectiveDateFrom, effectiveDateTo);
                }
            }
            else if (IsBoundedList(effectiveCode))
            {
                if (format is "CSV" or "EXCEL")
                {
                    if (_artifactStore is null) throw new InvalidOperationException("El almacenamiento de reportes no está disponible.");
                    reportRun.Content = await ExportListReportAsync(reportRun, reportTitle, filters, cancellationToken);
                }
                else
                {
                    var document = await ReadListDocumentAsync(effectiveCode, format, filters, cancellationToken);
                    reportRun.Content = BuildReportContent(effectiveCode, reportTitle, format, document.Rows, document.Columns,
                        document.Kpis, effectiveDateFrom, effectiveDateTo);
                }
            }
            else if (effectiveCode.Equals("PLATFORM_CHANGE_EVIDENCE", StringComparison.OrdinalIgnoreCase))
            {
                if (format is "CSV" or "EXCEL")
                {
                    if (_artifactStore is null) throw new InvalidOperationException("El almacenamiento de reportes no está disponible.");
                    reportRun.Content = await ExportPlatformChangeEvidenceAsync(reportRun, reportTitle, filters, cancellationToken);
                }
                else
                {
                    var document = await ReadPlatformDocumentAsync(effectiveCode, format, filters, effectiveDateFrom, effectiveDateTo, cancellationToken);
                    reportRun.Content = BuildReportContent(effectiveCode, reportTitle, format, document.Rows, document.Columns,
                        document.Kpis, effectiveDateFrom, effectiveDateTo);
                }
            }
            else
            {
                var rows = await BuildReportRowsAsync(effectiveCode, filters, effectiveDateFrom, effectiveDateTo,
                    cancellationToken, int.MaxValue);
                var exportColumns = ResolveReportColumns(effectiveCode, rows, selectedColumns);
                ReportExportCapacity.EnsureAvailable(format, rows.Count, exportColumns.Count);
                var kpis = BuildReportKpis(effectiveCode, rows);
                reportRun.Content = BuildReportContent(effectiveCode, reportTitle, format, rows, exportColumns, kpis,
                    effectiveDateFrom, effectiveDateTo);
            }
            reportRun.Status = "Completed";
            reportRun.CompletedAt = DateTimeOffset.UtcNow;
            reportRun.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (_db.Entry(reportRun).State == EntityState.Detached) _db.Attach(reportRun);
            reportRun.Status = "Cancelled";
            reportRun.CompletedAt = DateTimeOffset.UtcNow;
            reportRun.UpdatedAt = DateTimeOffset.UtcNow;
            reportRun.Error = "[RPT_CANCELLED] La generación fue cancelada antes de finalizar.";
            reportRun.Content = BuildReportFailureHtml(
                reportTitle,
                "RPT_CANCELLED",
                "La generación del reporte fue cancelada.",
                "Vuelva a ejecutar el reporte cuando el proceso pueda completarse sin interrupciones.",
                "La solicitud recibió una señal de cancelación.",
                effectiveDateFrom,
                effectiveDateTo);
            await _db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (_db.Entry(reportRun).State == EntityState.Detached) _db.Attach(reportRun);
            var failure = DescribeReportFailure(ex);
            reportRun.Status = "Failed";
            reportRun.CompletedAt = DateTimeOffset.UtcNow;
            reportRun.UpdatedAt = DateTimeOffset.UtcNow;
            reportRun.Error = $"[{failure.ErrorCode}] {failure.Summary}" +
                (string.IsNullOrWhiteSpace(failure.UserAction) ? string.Empty : $" Acción recomendada: {failure.UserAction}");
            reportRun.Content = BuildReportFailureHtml(
                reportTitle,
                failure.ErrorCode,
                failure.Summary,
                failure.UserAction,
                failure.TechnicalDetails,
                effectiveDateFrom,
                effectiveDateTo);
            await _db.SaveChangesAsync(CancellationToken.None);
        }

        await RegisteredRunNotice.FinishReportAsync(_db, reportRun, CancellationToken.None);
        return new ReportRunDto(
            reportRun.PublicId,
            reportRun.RunNumber,
            reportRun.ReportCode,
            reportRun.Format,
            reportRun.Status,
            reportRun.ContentType,
            reportRun.Error);

    }

    public Task<ReportRun?> GetRunMetadataAsync(Guid id, CancellationToken ct = default) =>
        ReadRunAsync(id, includeContent: false, ct);

    public Task<ReportRun?> GetRunAsync(Guid id, CancellationToken cancellationToken = default) =>
        ReadRunAsync(id, includeContent: true, cancellationToken);

    private async Task<ReportRun?> ReadRunAsync(Guid id, bool includeContent, CancellationToken cancellationToken)
    {
        if (includeContent && _reportActor is not null) await ValidateCurrentDownloadPermissionAsync(cancellationToken);
        var query = await CertificationPdfReportAccess.FilterAsync(_db.ReportRuns.AsNoTracking(), _db, _reportActor, cancellationToken, _directoryAuthorization);
        var metadata = await ReportRunMetadataQuery.Select(query.Where(x => x.PublicId == id)).SingleOrDefaultAsync(cancellationToken);
        if (metadata is null || !includeContent) return metadata;
        var locator = "database:" + id.ToString("D");
        // La condición se evalúa en SQL antes de traer Content. Tampoco se lee
        // PdfSnapshotJson al abrir el detalle o descargar el archivo terminado.
        metadata.Content = _db.Database.IsSqlServer()
            ? await query.Where(x => x.PublicId == id).Select(x => EF.Functions.DataLength(x.Content) <= 2_097_152
                ? x.Content : locator).SingleAsync(cancellationToken)
            : await query.Where(x => x.PublicId == id).Select(x => x.Content.Length <= 1_048_576
                ? x.Content : locator).SingleAsync(cancellationToken);
        return metadata;
    }

    public async Task<SATAxis.Application.Common.PagedResult<ReportRun>> SearchRunsAsync(
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken = default,
        string? format = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        string? entityType = null,
        DateOnly? requestedFrom = null,
        DateOnly? requestedTo = null,
        DateOnly? completedFrom = null,
        DateOnly? completedTo = null
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 300);
        var query = _db.ReportRuns.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted);
        query = await CertificationPdfReportAccess.FilterAsync(query, _db, _reportActor, cancellationToken, _directoryAuthorization);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.RunNumber, x => x.ReportCode, x => x.Format, x => x.Status, x => x.FiltersJson);
        }
        if (!string.IsNullOrWhiteSpace(format)) query = query.Where(x => x.Format == format.Trim().ToUpper());
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status.Trim());
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var reportCodes = ReportRunPresentationCatalog.ReportCodesFor(entityType.Trim());
            query = reportCodes.Count == 0
                ? query.Where(_ => false)
                : query.Where(x => reportCodes.Contains(x.ReportCode));
        }
        if (requestedFrom.HasValue || requestedTo.HasValue || completedFrom.HasValue || completedTo.HasValue)
        {
            var timeZone = await _systemTimeZone.GetAsync(cancellationToken);
            if (requestedFrom.HasValue)
            {
                var start = BusinessCalendarDate.StartUtc(requestedFrom.Value, timeZone);
                query = query.Where(x => x.RequestedAt >= start);
            }
            if (requestedTo.HasValue)
            {
                var end = BusinessCalendarDate.EndExclusiveUtc(requestedTo.Value, timeZone);
                query = query.Where(x => x.RequestedAt < end);
            }
            if (completedFrom.HasValue)
            {
                var start = BusinessCalendarDate.StartUtc(completedFrom.Value, timeZone);
                query = query.Where(x => x.CompletedAt.HasValue && x.CompletedAt.Value >= start);
            }
            if (completedTo.HasValue)
            {
                var end = BusinessCalendarDate.EndExclusiveUtc(completedTo.Value, timeZone);
                query = query.Where(x => x.CompletedAt.HasValue && x.CompletedAt.Value < end);
            }
        }
        var total = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var field = sortBy?.Trim().ToLowerInvariant();
        if (field is "report" or "context" or "status")
        {
            var sortedPage = await ReportRunListOrdering.PageAsync(query, field, descending, page, pageSize, cancellationToken,
                useSqlOrdering: _db.Database.IsSqlServer());
            return new SATAxis.Application.Common.PagedResult<ReportRun>(sortedPage, total, page, pageSize);
        }
        System.Linq.Expressions.Expression<Func<ReportRun, string>> formatLabel = x =>
            x.Format.ToUpper() == "EXCEL" || x.Format.ToUpper() == "XLS" || x.Format.ToUpper() == "XLSX" ? "Excel"
            : x.ContentType == "application/pdf" ? "PDF" : x.Format.ToUpper() == "PDF" ? "PDF imprimible" : x.Format.ToUpper();
        var ordered = sortBy?.Trim().ToLowerInvariant() switch
        {
            "format" => descending ? query.OrderBy(x => x.Format == "").ThenByDescending(formatLabel).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Format == "").ThenBy(formatLabel).ThenBy(x => x.Id),
            "requestedat" => descending ? query.OrderByDescending(x => x.RequestedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.RequestedAt).ThenBy(x => x.Id),
            "completedat" => descending ? query.OrderBy(x => x.CompletedAt == null).ThenByDescending(x => x.CompletedAt).ThenBy(x => x.Id) : query.OrderBy(x => x.CompletedAt == null).ThenBy(x => x.CompletedAt).ThenBy(x => x.Id),
            _ => query.OrderByDescending(x => x.RequestedAt).ThenByDescending(x => x.Id)
        };
        var items = await ReportRunMetadataQuery.Select(ordered
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);
        return new SATAxis.Application.Common.PagedResult<ReportRun>(items, total, page, pageSize);
    }

    internal async Task<UseCaseResponse> DeleteLocalReportDefinitionAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(ReportDefinition), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDefinitionDeleteAsync(id, reason, ct, submissionKey);
        return await ((AccessChangeTaskApplicationService)RequireLifecycleTasks()).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalReportDefinitionDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<ReportDefinition>(_db, request,
            () => ApplyDeleteDefinitionAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedDefinitionDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var definition = await _db.ReportDefinitions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (definition is null)
            {
                return UseCaseResponse.NotFound("No se encontró la definición de reporte.");
            }
            if (definition.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = definition.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDefinitionDeletionTaskIdAsync(definition.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDefinitionDelete(definition.PublicId, pendingTaskId.Value);
            }

            if (await HasDefinitionPendingAsync(definition.Id, null, ct))
                return UseCaseResponse.Conflict("La entidad tiene una propuesta de cambio pendiente.");

            var blocked = await ValidateDefinitionDeleteBlockersAsync(definition, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = DefinitionSnapshot(definition);
            var after = before with { IsDeleted = true };
            var evaluator = _reportActor is null ? null : new ResourcePermissionEvaluator(_db, _reportActor);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(evaluator, nameof(ReportDefinition), [ExecutionOperationTypes.Delete], ct);
            var prepared = await LocalCatalogDeletion.PrepareAsync(RequireLifecycleTasks(), definition, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.ReportDefinitionEntityType,
                    definition.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar definición de reporte",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion", RequiredResourcePermissionKeys: requiredPermissions),
                ct);
            if (prepared.Value is not AccessChangeTaskDto task || (int)prepared.Status >= 400)
                throw new InvalidOperationException("No se pudo registrar la eliminación gobernada.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<ReportDefinition>(_db, taskId, definition.Id, ct);
            }
            if (_audit is not null)
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(ReportDefinition), ExecutionOperationTypes.Delete)], false, ct);
                await _audit.WriteCapturedChangeAsync("RequestReportDefinitionDeletion", nameof(ReportDefinition),
                    definition.PublicId, before, after, new { TaskId = task.Id }, operationReason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct,
                    module: "IAM", category: "Reportes");
            }
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteDefinitionAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        bool reasonRequired = false,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var definition = publicId.HasValue
                ? await _db.ReportDefinitions.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.ReportDefinitions.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (definition is null)
            {
                return UseCaseResponse.NotFound("No se encontró la definición de reporte.");
            }
            await _db.Entry(definition).ReloadAsync(ct);
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            var inheritedReason = local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason;
            if (executionQueueItemId.HasValue)
            {
                var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.Id == executionQueueItemId.Value)
                    .Select(x => new { x.PublicId, x.PayloadJson }).SingleAsync(ct);
                inheritedReason = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId)
                    ?? throw new InvalidOperationException("La baja aprobada del Reporte no conserva la procedencia de Motivo.");
                var evidence = await _db.AccessChangeEntitySnapshots.AsNoTracking()
                    .SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId && !x.IsDeleted, ct);
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId,
                    nameof(ReportDefinition), definition.Id, ExecutionQueueTypes.OperationalCatalogLifecycle,
                    evidence.AfterJson, [ExecutionOperationTypes.Delete], ct);
                if (checkpoint.Applied) return UseCaseResponse.Ok(new { deleted = true, id = definition.PublicId, executionQueueItemId });
                checkpoint.RequireVersion(definition.RowVersion);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(DefinitionSnapshot(definition)), evidence.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(DefinitionSnapshot(definition) with { IsDeleted = true }), evidence.AfterJson);
            }
            if (await HasDefinitionPendingAsync(definition.Id, executionQueueItemId, ct))
                return UseCaseResponse.Conflict("La entidad tiene otra propuesta de cambio pendiente.");
            if (definition.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = definition.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateDefinitionDeleteBlockersAsync(definition, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = DefinitionSnapshot(definition);
            LocalCatalogDeletion.Require(local, definition, before, before with { IsDeleted = true });
            definition.IsDeleted = true;
            definition.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);

            if (_audit is not null)
            {
                var after = new { snapshot = DefinitionSnapshot(definition), executionQueueItemId };
                if (inheritedReason is not null)
                    await _audit.WriteOperationReasonAsync("Delete", nameof(ReportDefinition), definition.PublicId,
                        before, after, inheritedReason.Reason, inheritedReason.Context, ct,
                        module: "IAM", category: "Reportes",
                        message: "Se eliminó lógicamente la definición de reporte sin modificar su historia.");
                else
                    await _audit.WriteCapturedOperationReasonAsync("Delete", nameof(ReportDefinition), definition.PublicId,
                        before, after, operationReason ?? string.Empty, reasonRequired, ct,
                        module: "IAM", category: "Reportes",
                        message: "Se eliminó lógicamente la definición de reporte sin modificar su historia.");
            }
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, definition, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = definition.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateDefinitionDeleteBlockersAsync(
        ReportDefinition definition,
        CancellationToken cancellationToken
    )
    {
        var activeRunStatuses = new[] { "Pending", "Scheduled", "Running" };
        var activeRunCount = await _db.ReportRuns.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.ReportDefinitionId == definition.Id
                             && activeRunStatuses.Contains(x.Status), cancellationToken);
        var scheduledJobCount = await _db.ScheduledJobs.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && x.JobType == "Report"
                             && x.Code == definition.Code, cancellationToken);
        if (activeRunCount == 0 && scheduledJobCount == 0)
        {
            return null;
        }

        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "report-definition-has-live-dependencies",
            entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
            blockers = new[]
            {
                new { entity = nameof(ReportRun), field = nameof(ReportRun.ReportDefinitionId), count = activeRunCount },
                new { entity = nameof(ScheduledJob), field = nameof(ScheduledJob.Code), count = scheduledJobCount }
            }.Where(x => x.count > 0).ToArray(),
            message = "La definición tiene ejecuciones activas o procesos programados no eliminados. Finalice las ejecuciones y retire primero esos procesos."
        });
    }

    private async Task<Guid?> PendingDefinitionDeletionTaskIdAsync(
        long definitionId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.ReportDefinitionEntityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == definitionId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private IAccessChangeTaskApplicationService RequireLifecycleTasks()
    {
        return _tasks ?? throw new InvalidOperationException("El gobierno de definiciones de reporte no está disponible.");
    }

    private static UseCaseResponse PendingDefinitionDelete(
        Guid id,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.ReportDefinitionEntityType,
            id,
            deletionTaskId = taskId,
            message = "La definición de reporte ya tiene una eliminación pendiente."
        });
    }

    private static ReportDefinitionSnapshot DefinitionSnapshot(
        ReportDefinition definition
    )
    {
        return new(
            definition.Id,
            definition.PublicId,
            definition.Code,
            definition.Name,
            definition.Description,
            definition.Category,
            definition.DefaultFormat,
            definition.QueryType,
            definition.CreationPending,
            definition.IsActive,
            definition.IsDeleted);
    }

    private sealed record ReportDefinitionSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string Description,
        string Category,
        string DefaultFormat,
        string QueryType,
        bool CreationPending,
        bool IsActive,
        bool IsDeleted
    );

    private async Task<List<Dictionary<string, string>>> BuildReportRowsAsync(
        string code,
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        CancellationToken cancellationToken,
        int? limitOverride = null
    )
    {
        var normalized = EffectiveReportCode(code, filters).ToUpperInvariant();
        var limit = limitOverride ?? ReportLimit(filters);
        ValidateScopedReportFilters(normalized, filters);

        if (normalized == "APPROVAL_HISTORY")
            return await BuildApprovalRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);

        if (normalized == "PLATFORM_CHANGE_EVIDENCE")
        {
            return await BuildPlatformChangeEvidenceRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "LOAD_EVENTS" || normalized.Contains("LOAD") || normalized.Contains("CARGA"))
        {
            return await BuildLoadEventRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "ORG_STRUCTURE")
        {
            return await BuildOrgStructureRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "ORG_PERSONNEL_BY_POSITION")
        {
            return await BuildPersonnelRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "LIST_PERSONS")
        {
            return await BuildPersonListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_APPLICATIONS")
        {
            return await BuildApplicationListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_TRIBES")
        {
            return await BuildAgileStructureListRowsAsync(AgileStructureKinds.Tribe, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_SQUADS")
        {
            return await BuildAgileStructureListRowsAsync(AgileStructureKinds.Squad, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_CHAPTERS")
        {
            return await BuildAgileStructureListRowsAsync(AgileStructureKinds.Chapter, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_GUILDS")
        {
            return await BuildAgileStructureListRowsAsync(AgileStructureKinds.Guild, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_ROLES")
        {
            return await BuildAgileRolesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_ROLE_CONFIGURATIONS")
        {
            return await BuildAgileRoleConfigurationsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_AGILE_OVERVIEW")
        {
            return await BuildAgileOverviewListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ORGANIZATION_UNITS")
        {
            return await BuildOrganizationUnitsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ORGANIZATION_UNIT_TYPES")
        {
            return await BuildOrganizationUnitTypesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_BUSINESS_PROCESSES")
        {
            return await BuildBusinessProcessesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_COST_CENTERS")
        {
            return await BuildCostCentersListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_POSITIONS")
        {
            return await BuildPositionsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_LABOR_ROLES")
        {
            return await BuildLaborRolesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_TECHNICAL_PLATFORMS")
        {
            return await BuildTechnicalPlatformsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_TECHNICAL_ROLES")
        {
            return await BuildTechnicalAccessCatalogListRowsAsync(true, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_TECHNICAL_PERMISSIONS")
        {
            return await BuildTechnicalAccessCatalogListRowsAsync(false, filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCOUNTS")
        {
            return await BuildAccountsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_TECHNICAL_CONNECTIONS")
        {
            return await BuildTechnicalConnectionsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_CONNECTORS")
        {
            return await BuildConnectorsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_SYS_USERS")
        {
            return await BuildSysUsersListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_SYS_GROUPS")
        {
            return await BuildSysGroupsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_SYS_ROLES")
        {
            return await BuildSysRolesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCESS_CHANGE_TASKS")
        {
            return await BuildAccessChangeTasksListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCESS_REMEDIATION_TASKS")
        {
            return await BuildAccessRemediationTasksListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACTION_GOVERNANCE_POLICIES")
        {
            return await BuildActionGovernancePoliciesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCESS_GOVERNANCE_POLICIES")
        {
            return await BuildAccessGovernancePoliciesListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_CERTIFICATION_CAMPAIGNS")
        {
            return await BuildCertificationCampaignsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_CERTIFICATION_RUNS")
        {
            return await BuildCertificationRunsListRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCESS_DEVIATIONS")
        {
            return await BuildAccessDeviationsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "LIST_ACCESS_POLICY_EXCEPTIONS")
        {
            return await BuildAccessPolicyExceptionsListRowsAsync(filters, limit, cancellationToken);
        }
        if (normalized == "EXPECTED_MODEL" || normalized.Contains("EXPECTED"))
        {
            return await BuildExpectedAccessRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized.Contains("SOD"))
        {
            return await BuildSoDRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized == "CERT_DEVIATIONS")
        {
            return await BuildDeviationRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized.Contains("DEV"))
        {
            return await BuildDeviationRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized.Contains("REM") || normalized.Contains("RMD"))
        {
            return await BuildRemediationRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized.Contains("AUD"))
        {
            return await BuildAuditRowsAsync(normalized, filters, dateFrom, dateTo, limit, cancellationToken);
        }
        if (normalized.Contains("CERT") || normalized.Contains("CAMPAIGN"))
        {
            return await BuildCertificationRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
        }
        return await BuildAccessRowsAsync(filters, dateFrom, dateTo, limit, cancellationToken);
    }

    private static void ValidateScopedReportFilters(string code, IReadOnlyDictionary<string, string> filters)
    {
        foreach (var (key, value) in filters)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (key.Equals("catalogScope",StringComparison.OrdinalIgnoreCase)
                && (code != "LIST_ORGANIZATION_UNITS" || value != "table"))
                throw new ArgumentException("El alcance del catálogo no corresponde al reporte solicitado.");
            if (code == "PLATFORM_CHANGE_EVIDENCE" && key.ToLowerInvariant() is not
                ("provider" or "account_public_id" or "person_public_id" or "operation"
                    or "evidence_status" or "verification_status" or "datefrom" or "dateto"
                    or "sortby" or "sortdir" or "reporttimezone" or "selectedcolumns"
                    or "sourcecode" or "customreportname" or "limit"))
                throw new ArgumentException($"El filtro '{key}' no corresponde al reporte '{code}'.");
            var allowed = key.ToLowerInvariant() switch
            {
                "requester_public_id" or "decider_public_id" or "application_public_id" or "connector_public_id"
                    => code == "APPROVAL_HISTORY",
                "account_public_id" => code is "APPROVAL_HISTORY" or "PLATFORM_CHANGE_EVIDENCE",
                "person_public_id" => code is "APPROVAL_HISTORY" or "PLATFORM_CHANGE_EVIDENCE" or "ORG_PERSONNEL_BY_POSITION"
                    || IsOperationalAccessReport(code),
                "technical_platform_public_id" => code is "APPROVAL_HISTORY" or "EXPECTED_MODEL"
                    || IsOperationalAccessReport(code),
                "organization_unit_public_id" or "cost_center_public_id" or "position_public_id"
                    => code == "ORG_PERSONNEL_BY_POSITION",
                "organization_unit_type_public_id" => code is "ORG_STRUCTURE" or "ORG_PERSONNEL_BY_POSITION",
                "labor_role_public_id" => code is "ORG_PERSONNEL_BY_POSITION" or "EXPECTED_MODEL",
                "applicationid" => IsOperationalAccessReport(code),
                "campaignid" or "certificationcampaignid" => code is "CERT_CAMPAIGN_RESULTS" or "REMEDIATION",
                "runid" or "certificationcampaignrunid" => code == "CERT_CAMPAIGN_RESULTS",
                "campaign" => code is "CERT_CAMPAIGN_RESULTS" or "REMEDIATION",
                "run" => code == "CERT_CAMPAIGN_RESULTS",
                _ => true
            };
            if (!allowed) throw new ArgumentException($"El filtro '{key}' no corresponde al reporte '{code}'.");
            if ((key.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
                    || key.EndsWith("_public_id", StringComparison.OrdinalIgnoreCase)
                    || key.Equals("run", StringComparison.OrdinalIgnoreCase))
                && !Guid.TryParse(value, out _))
                throw new ArgumentException($"El filtro '{key}' debe contener un identificador válido.");
        }
        if (code is "CERT_CAMPAIGN_RESULTS" or "REMEDIATION")
            TryGuidFilter(filters, "campaignId", "certificationCampaignId");
        if (code == "CERT_CAMPAIGN_RESULTS")
            TryGuidFilter(filters, "runId", "certificationCampaignRunId", "run");
    }


    private async Task<List<Dictionary<string, string>>> BuildPlatformChangeEvidenceRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken
    )
    {
        const string sql = """
IF OBJECT_ID(N'sataxis.PlatformAccessChangeEvidence', N'U') IS NULL
BEGIN
    SELECT CAST(NULL AS bigint) EvidenceId,CAST(NULL AS datetimeoffset) StartedAt,CAST(NULL AS datetimeoffset) FinishedAt,
           CAST(NULL AS bigint) AccessRemediationTaskId,CAST(NULL AS nvarchar(64)) TaskNumber,
           CAST(NULL AS bigint) ExecutionQueueItemId,CAST(NULL AS nvarchar(128)) CorrelationId,
           CAST(NULL AS nvarchar(220)) PersonName,CAST(NULL AS nvarchar(80)) EmployeeNumber,
           CAST(NULL AS nvarchar(220)) AccountName,CAST(NULL AS nvarchar(450)) ResolvedAccountName,
           CAST(NULL AS nvarchar(256)) ExternalAccountId,CAST(NULL AS nvarchar(128)) ConnectorCode,
           CAST(NULL AS nvarchar(220)) ConnectorName,
           CAST(NULL AS nvarchar(64)) PlatformType,CAST(NULL AS nvarchar(32)) Operation,
           CAST(NULL AS nvarchar(128)) PermissionCode,CAST(NULL AS nvarchar(220)) AccessName,
           CAST(NULL AS bigint) TechnicalAccessResourceId,
           CAST(NULL AS nvarchar(512)) ResourceExternalReference,
           CAST(NULL AS nvarchar(512)) ResolvedResourceExternalReference,
           CAST(NULL AS nvarchar(1000)) Target,
           CAST(NULL AS nvarchar(32)) EvidenceStatus,CAST(NULL AS nvarchar(max)) ResultJson,
           CAST(NULL AS nvarchar(4000)) ResultMessage,CAST(NULL AS nvarchar(16)) Verified,
           CAST(NULL AS nvarchar(32)) VerificationStatus,CAST(NULL AS nvarchar(max)) VerificationJson,
           CAST(NULL AS nvarchar(max)) Error,
           CAST(NULL AS nvarchar(128)) CommandHash
    WHERE 1=0;
    RETURN;
END;
SELECT
       e.Id EvidenceId,e.StartedAt,e.FinishedAt,e.AccessRemediationTaskId,t.TaskNumber,
       e.ExecutionQueueItemId,
       COALESCE(
           CASE WHEN ISJSON(e.RequestJson)=1 THEN NULLIF(JSON_VALUE(e.RequestJson,N'$.correlationId'),N'') END,
           q.CorrelationId) CorrelationId,
       NULLIF(LTRIM(RTRIM(COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N''))),N'') PersonName,
       p.EmployeeNumber,a.Username AccountName,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.resolvedAccountName') END ResolvedAccountName,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.externalAccountId') END ExternalAccountId,
       c.Code ConnectorCode,c.Name ConnectorName,e.PlatformType,e.Operation,
       pm.Code PermissionCode,COALESCE(pm.Name,r.Name,N'') AccessName,
       TRY_CONVERT(bigint,CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.id') END) TechnicalAccessResourceId,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.externalReference') END ResourceExternalReference,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.resolvedExternalReference') END ResolvedResourceExternalReference,
       e.Target,e.Status EvidenceStatus,e.ResultJson,
       CASE WHEN ISJSON(e.ResultJson)=1 THEN JSON_VALUE(e.ResultJson,N'$.Message') END ResultMessage,
       CASE WHEN ISJSON(e.VerificationJson)=1 THEN JSON_VALUE(e.VerificationJson,N'$.Verified') END Verified,
       CASE WHEN ISJSON(e.VerificationJson)=1 THEN JSON_VALUE(e.VerificationJson,N'$.Status') END VerificationStatus,
       e.VerificationJson,e.Error,e.CommandHash
FROM sataxis.PlatformAccessChangeEvidence e
LEFT JOIN sataxis.ExecutionQueueItem q ON q.Id=e.ExecutionQueueItemId
LEFT JOIN sataxis.AccessRemediationTask t ON t.Id=e.AccessRemediationTaskId
LEFT JOIN sataxis.Person p ON p.Id=e.PersonId
LEFT JOIN sataxis.Account a ON a.Id=e.AccountId
LEFT JOIN sataxis.Connector c ON c.Id=e.ConnectorId
LEFT JOIN sataxis.TechnicalPermission pm ON pm.Id=e.TechnicalPermissionId
LEFT JOIN sataxis.TechnicalRole r ON r.Id=e.TechnicalRoleId
WHERE e.IsDeleted=0
  AND (@dateFrom IS NULL OR e.StartedAt>=@dateFrom)
  AND (@dateTo IS NULL OR e.StartedAt<=@dateTo)
  AND (@personPublicId IS NULL OR p.PublicId=TRY_CONVERT(uniqueidentifier,@personPublicId))
  AND (@accountPublicId IS NULL OR a.PublicId=TRY_CONVERT(uniqueidentifier,@accountPublicId))
  AND (@provider IS NULL OR e.PlatformType=@provider)
  AND (@operation IS NULL OR e.Operation=@operation)
  AND (@evidenceStatus IS NULL OR e.Status=@evidenceStatus)
  AND (@verificationStatus IS NULL OR (ISJSON(e.VerificationJson)=1 AND JSON_VALUE(e.VerificationJson,N'$.Status')=@verificationStatus))
ORDER BY e.StartedAt DESC,e.Id DESC;
""";
        var personPublicId = TryGuidFilter(filters, "person_public_id");
        var accountPublicId = TryGuidFilter(filters, "account_public_id");
        var records = await AgileRawSqlStore.QueryAsync(
            _db,
            sql,
            cancellationToken,
            PlatformChangeEvidenceParameters(filters, dateFrom, dateTo, personPublicId, accountPublicId));

        var rows = records.Select(MapPlatformChangeEvidenceRow).ToList();
        return ReportRowOrdering.Apply(rows, filters, limit, "PLATFORM_CHANGE_EVIDENCE");
    }

    private async Task<PlatformChangeEvidencePage> QueryPlatformChangeEvidencePageAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int requestedPage,
        int pageSize,
        CancellationToken cancellationToken
    )
    {
        if (!_db.Database.IsSqlServer())
            return await ReadPlatformChangeEvidencePageAsync(filters, dateFrom, dateTo, requestedPage, pageSize, cancellationToken);
        return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
            ct => ReadPlatformChangeEvidencePageAsync(filters, dateFrom, dateTo, requestedPage, pageSize, ct),
            cancellationToken, IsolationLevel.Snapshot);
    }

    private async Task<PlatformChangeEvidencePage> ReadPlatformChangeEvidencePageAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int requestedPage,
        int pageSize,
        CancellationToken cancellationToken
    )
    {
        const string aggregateSql = """
IF OBJECT_ID(N'sataxis.PlatformAccessChangeEvidence', N'U') IS NULL
BEGIN
    SELECT CAST(0 AS bigint) Total,CAST(0 AS bigint) PersonCount,CAST(0 AS bigint) AccountCount,CAST(0 AS bigint) ProviderCount;
    RETURN;
END;
SELECT COUNT_BIG(1) Total,
       COUNT_BIG(DISTINCT e.PersonId) PersonCount,
       COUNT_BIG(DISTINCT e.AccountId) AccountCount,
       COUNT_BIG(DISTINCT NULLIF(e.PlatformType,N'')) ProviderCount
FROM sataxis.PlatformAccessChangeEvidence e
LEFT JOIN sataxis.Person p ON p.Id=e.PersonId
LEFT JOIN sataxis.Account a ON a.Id=e.AccountId
WHERE e.IsDeleted=0
  AND (@dateFrom IS NULL OR e.StartedAt>=@dateFrom)
  AND (@dateTo IS NULL OR e.StartedAt<=@dateTo)
  AND (@personPublicId IS NULL OR p.PublicId=TRY_CONVERT(uniqueidentifier,@personPublicId))
  AND (@accountPublicId IS NULL OR a.PublicId=TRY_CONVERT(uniqueidentifier,@accountPublicId))
  AND (@provider IS NULL OR e.PlatformType=@provider)
  AND (@operation IS NULL OR e.Operation=@operation)
  AND (@evidenceStatus IS NULL OR e.Status=@evidenceStatus)
  AND (@verificationStatus IS NULL OR (ISJSON(e.VerificationJson)=1 AND JSON_VALUE(e.VerificationJson,N'$.Status')=@verificationStatus));
""";
        var personPublicId = TryGuidFilter(filters, "person_public_id");
        var accountPublicId = TryGuidFilter(filters, "account_public_id");
        var parameters = PlatformChangeEvidenceParameters(filters, dateFrom, dateTo, personPublicId, accountPublicId);
        var aggregates = (await AgileRawSqlStore.QueryAsync(_db, aggregateSql, cancellationToken, parameters))
            .SingleOrDefault() ?? new Dictionary<string, object?>();
        var total = checked((int)Math.Min(int.MaxValue, ReportSqlLong(aggregates, "Total")));
        var pageCount = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(requestedPage, 1, pageCount);
        if (total == 0)
        {
            return new PlatformChangeEvidencePage([], 0, page, PlatformChangeEvidenceKpis(aggregates));
        }

        var rows = new List<Dictionary<string, string>>(pageSize);
        await foreach (var row in ReadPlatformChangeEvidenceAsync(filters, dateFrom, dateTo,
            cancellationToken, (page - 1) * pageSize, pageSize)) rows.Add(row);
        return new PlatformChangeEvidencePage(
            rows,
            total,
            page,
            PlatformChangeEvidenceKpis(aggregates));
    }

    private static string PlatformChangeEvidenceRowsSql(IReadOnlyDictionary<string, string> filters, bool paged)
    {
        var selected = ReadSelectedColumns(filters);
        var error = selected.Count > 0 && !selected.Contains("error", StringComparer.OrdinalIgnoreCase)
            ? "CAST(NULL AS nvarchar(max))" : "NULLIF(e.Error,N'')";
        var sql = $"""
SELECT
       e.Id EvidenceId,e.StartedAt,e.FinishedAt,e.AccessRemediationTaskId,t.TaskNumber,
       e.ExecutionQueueItemId,
       COALESCE(
           CASE WHEN ISJSON(e.RequestJson)=1 THEN NULLIF(JSON_VALUE(e.RequestJson,N'$.correlationId'),N'') END,
           q.CorrelationId) CorrelationId,
       NULLIF(LTRIM(RTRIM(COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N''))),N'') PersonName,
       p.EmployeeNumber,a.Username AccountName,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.resolvedAccountName') END ResolvedAccountName,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.externalAccountId') END ExternalAccountId,
       c.Code ConnectorCode,c.Name ConnectorName,e.PlatformType,e.Operation,
       pm.Code PermissionCode,COALESCE(pm.Name,r.Name,N'') AccessName,
       TRY_CONVERT(bigint,CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.id') END) TechnicalAccessResourceId,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.externalReference') END ResourceExternalReference,
       CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.resolvedExternalReference') END ResolvedResourceExternalReference,
       e.Target,e.Status EvidenceStatus,
       CASE WHEN ISJSON(e.ResultJson)=1 THEN JSON_VALUE(e.ResultJson,N'$.Message') END ResultMessage,
       CASE WHEN ISJSON(e.VerificationJson)=1 THEN JSON_VALUE(e.VerificationJson,N'$.Verified') END Verified,
       CASE WHEN ISJSON(e.VerificationJson)=1 THEN JSON_VALUE(e.VerificationJson,N'$.Status') END VerificationStatus,
       {error} Error,e.CommandHash
FROM sataxis.PlatformAccessChangeEvidence e
LEFT JOIN sataxis.ExecutionQueueItem q ON q.Id=e.ExecutionQueueItemId
LEFT JOIN sataxis.AccessRemediationTask t ON t.Id=e.AccessRemediationTaskId
LEFT JOIN sataxis.Person p ON p.Id=e.PersonId
LEFT JOIN sataxis.Account a ON a.Id=e.AccountId
LEFT JOIN sataxis.Connector c ON c.Id=e.ConnectorId
LEFT JOIN sataxis.TechnicalPermission pm ON pm.Id=e.TechnicalPermissionId
LEFT JOIN sataxis.TechnicalRole r ON r.Id=e.TechnicalRoleId
WHERE e.IsDeleted=0
  AND (@dateFrom IS NULL OR e.StartedAt>=@dateFrom)
  AND (@dateTo IS NULL OR e.StartedAt<=@dateTo)
  AND (@personPublicId IS NULL OR p.PublicId=TRY_CONVERT(uniqueidentifier,@personPublicId))
  AND (@accountPublicId IS NULL OR a.PublicId=TRY_CONVERT(uniqueidentifier,@accountPublicId))
  AND (@provider IS NULL OR e.PlatformType=@provider)
  AND (@operation IS NULL OR e.Operation=@operation)
  AND (@evidenceStatus IS NULL OR e.Status=@evidenceStatus)
  AND (@verificationStatus IS NULL OR (ISJSON(e.VerificationJson)=1 AND JSON_VALUE(e.VerificationJson,N'$.Status')=@verificationStatus))
ORDER BY {PlatformChangeEvidenceOrderBy(filters)}
""";
        return sql + (paged ? " OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY;" : ";");
    }

    private static Dictionary<string, object?> PlatformChangeEvidenceParameters(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        Guid? personPublicId,
        Guid? accountPublicId
    ) => new()
    {
        ["@dateFrom"] = dateFrom,
        ["@dateTo"] = dateTo,
        ["@personPublicId"] = personPublicId?.ToString(),
        ["@accountPublicId"] = accountPublicId?.ToString(),
        ["@provider"] = OptionalReportFilter(filters, "provider"),
        ["@operation"] = OptionalReportFilter(filters, "operation"),
        ["@evidenceStatus"] = OptionalReportFilter(filters, "evidence_status"),
        ["@verificationStatus"] = OptionalReportFilter(filters, "verification_status")
    };

    private static string? OptionalReportFilter(IReadOnlyDictionary<string, string> filters, string key) =>
        filters.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static string PlatformChangeEvidenceOrderBy(IReadOnlyDictionary<string, string> filters)
    {
        var field = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(field)) return "e.StartedAt DESC,e.Id DESC";
        ReportRowOrdering.EnsureSortable("PLATFORM_CHANGE_EVIDENCE", field);
        var expression = field switch
        {
            "finalizado" => "e.FinishedAt",
            "tarea" => "ISNULL(NULLIF(LTRIM(RTRIM(t.TaskNumber)),N''),CONVERT(nvarchar(32),e.AccessRemediationTaskId))",
            "cola" => "e.ExecutionQueueItemId",
            "correlacion_tecnica" => "COALESCE(CASE WHEN ISJSON(e.RequestJson)=1 THEN NULLIF(JSON_VALUE(e.RequestJson,N'$.correlationId'),N'') END,q.CorrelationId)",
            "persona" => "COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N'')",
            "legajo" => "p.EmployeeNumber",
            "cuenta" => "a.Username",
            "cuenta_resuelta" => "CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.resolvedAccountName') END",
            "id_externo_cuenta" => "CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.account.externalAccountId') END",
            "codigo_conector" => "c.Code",
            "conector" => "c.Name",
            "plataforma" => "e.PlatformType",
            "operacion" => "e.Operation",
            "codigo_permiso" => "pm.Code",
            "permiso" => "COALESCE(pm.Name,r.Name,N'')",
            "recurso" => "TRY_CONVERT(bigint,CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.id') END)",
            "referencia_recurso" => "CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.externalReference') END",
            "identidad_recurso" => "CASE WHEN ISJSON(e.RequestJson)=1 THEN JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.resolvedExternalReference') END",
            "destino" => "e.Target",
            "estado" => "e.Status",
            "resultado" => "CASE WHEN ISJSON(e.ResultJson)=1 THEN JSON_VALUE(e.ResultJson,N'$.Message') END",
            "verificacion" => PlatformVerificationOrderExpression(),
            "error" => "e.Error",
            "huella_operacion" => "e.CommandHash",
            "fuente" => "N'sataxis.PlatformAccessChangeEvidence'",
            _ => "e.StartedAt"
        };
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase)
            ? "ASC"
            : "DESC";
        var tie = "CONVERT(nvarchar(20),e.Id) COLLATE Latin1_General_100_BIN2 ASC";
        if (ReportRowOrdering.IsInstant(field))
            return $"CASE WHEN {expression} IS NULL THEN 1 ELSE 0 END,{expression} {direction},{tie}";
        var fallback = PlatformEvidenceEmptyValue(field).Replace("'", "''", StringComparison.Ordinal);
        var text = $"ISNULL(NULLIF(LTRIM(RTRIM(CONVERT(nvarchar(max),{expression}))),N''),N'{fallback}')";
        var missing = string.Join(',', ReportRowOrdering.MissingValues.Select(value => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'"));
        return $"CASE WHEN {text} COLLATE Modern_Spanish_100_CI_AS IN ({missing}) THEN 1 ELSE 0 END,{text} COLLATE Modern_Spanish_100_CI_AI {direction},{tie}";
    }

    private static IReadOnlyDictionary<string, string> PlatformChangeEvidenceKpis(
        IReadOnlyDictionary<string, object?> aggregates
    ) => new Dictionary<string, string>
    {
        ["Identidades"] = ReportSqlLong(aggregates, "PersonCount").ToString(CultureInfo.InvariantCulture),
        ["Cuentas"] = ReportSqlLong(aggregates, "AccountCount").ToString(CultureInfo.InvariantCulture),
        ["Proveedores técnicos"] = ReportSqlLong(aggregates, "ProviderCount").ToString(CultureInfo.InvariantCulture),
        ["Operaciones"] = ReportSqlLong(aggregates, "Total").ToString(CultureInfo.InvariantCulture)
    };

    private static long ReportSqlLong(IReadOnlyDictionary<string, object?> row, string name) =>
        row.TryGetValue(name, out var value) && value is not null && value is not DBNull
            ? Convert.ToInt64(value, CultureInfo.InvariantCulture)
            : 0L;

    private Dictionary<string, string> MapPlatformChangeEvidenceRow(IReadOnlyDictionary<string, object?> record) => new()
    {
        ["__sort_id"] = ReportSqlText(record, "EvidenceId", ""),
        ["fecha"] = ReportSqlDate(record, "StartedAt"),
        ["finalizado"] = ReportSqlDate(record, "FinishedAt"),
        ["tarea"] = ReportSqlText(record, "TaskNumber", ReportSqlText(record, "AccessRemediationTaskId", "Sin tarea de remediación vinculada")),
        ["cola"] = ReportSqlText(record, "ExecutionQueueItemId", "Sin elemento de cola vinculado"),
        ["correlacion_tecnica"] = ReportSqlText(record, "CorrelationId", "—"),
        ["persona"] = ReportSqlText(record, "PersonName", "Sin identidad vinculada"),
        ["legajo"] = ReportSqlText(record, "EmployeeNumber", "—"),
        ["cuenta"] = ReportSqlText(record, "AccountName", "Sin cuenta vinculada"),
        ["cuenta_resuelta"] = ReportSqlText(record, "ResolvedAccountName", "—"),
        ["id_externo_cuenta"] = ReportSqlText(record, "ExternalAccountId", "—"),
        ["codigo_conector"] = ReportSqlText(record, "ConnectorCode", "—"),
        ["conector"] = ReportSqlText(record, "ConnectorName", "Sin conector vinculado"),
        ["plataforma"] = ReportSqlText(record, "PlatformType", "No informada"),
        ["operacion"] = ReportSqlText(record, "Operation", "No informada"),
        ["codigo_permiso"] = ReportSqlText(record, "PermissionCode", "—"),
        ["permiso"] = ReportSqlText(record, "AccessName", "Sin Permiso Técnico vinculado"),
        ["recurso"] = ReportSqlText(record, "TechnicalAccessResourceId", "Sin Recurso Técnico vinculado"),
        ["referencia_recurso"] = ReportSqlText(record, "ResourceExternalReference", "—"),
        ["identidad_recurso"] = ReportSqlText(record, "ResolvedResourceExternalReference", "—"),
        ["destino"] = ReportSqlText(record, "Target", "No informado"),
        ["estado"] = ReportSqlText(record, "EvidenceStatus", "No informado"),
        ["resultado"] = ReportSqlText(record, "ResultMessage", "Sin resultado registrado"),
        ["verificacion"] = ReportVerificationLabel(record),
        ["detalle_resultado"] = ReportSqlText(record, "ResultJson", "{}"),
        ["detalle_verificacion"] = ReportSqlText(record, "VerificationJson", "{}"),
        ["error"] = ReportSqlText(record, "Error", "—"),
        ["huella_operacion"] = ReportSqlText(record, "CommandHash", "—"),
        ["fuente"] = "sataxis.PlatformAccessChangeEvidence"
    };

    private sealed record PlatformChangeEvidencePage(
        List<Dictionary<string, string>> Rows,
        int Total,
        int Page,
        IReadOnlyDictionary<string, string> Kpis);

    private static string ReportSqlText(
        IReadOnlyDictionary<string, object?> row,
        string name,
        string fallback
    )
    {
        if (!row.TryGetValue(name, out var value) || value is null || value is DBNull)
        {
            return fallback;
        }
        var text = Convert.ToString(value)?.Trim();
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }

    private string ReportSqlDate(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var value) || value is null || value is DBNull) return "—";
        if (value is DateTimeOffset offset) return FormatDate(offset);
        return DateTimeOffset.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? FormatDate(parsed) : "—";
    }

    private static string ReportVerificationLabel(IReadOnlyDictionary<string, object?> row)
    {
        var verified = ReportSqlText(row, "Verified", "").ToUpperInvariant() switch { "TRUE" or "1" => "Sí", "FALSE" or "0" => "No", _ => "No informada" };
        var rawStatus = ReportSqlText(row, "VerificationStatus", "");
        var status = rawStatus.ToUpperInvariant() switch
        {
            "VERIFIED" => "Verificada", "EXECUTED" => "Ejecutada",
            "VERIFICATIONFAILED" => "Verificación fallida", "FAILED" or "ERROR" => "Fallida",
            "DRYRUNCOMPLETED" => "Prueba completada", "COMPLETED" or "SUCCESS" or "SUCCEEDED" => "Completada",
            "PENDING" => "Pendiente", "RUNNING" => "En ejecución", "NOTVERIFIED" => "No verificada",
            "NOTSUPPORTED" or "UNSUPPORTED" => "No admitida", "UNAVAILABLE" => "No disponible", "" => "Sin estado",
            _ => "Estado no reconocido"
        };
        return verified + " · " + status;
    }

    private async Task<List<Dictionary<string, string>>> BuildCertificationRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        CertificationItemWindow? window = null
    )
    {
        var requestedCampaignId = TryGuidFilter(filters, "campaignId", "certificationCampaignId");
        var requestedRunId = TryGuidFilter(filters, "runId", "certificationCampaignRunId", "run");
        var requestedRun = requestedRunId.HasValue
            ? window is not null ? window.Runs.Values.FirstOrDefault(run => run.PublicId == requestedRunId.Value)
            : await _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => !x.IsDeleted && x.PublicId == requestedRunId.Value, cancellationToken)
            : null;
        if (requestedRun is not null && requestedCampaignId.HasValue
            && !await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().AnyAsync(x =>
                x.Id == requestedRun.CertificationCampaignId && x.PublicId == requestedCampaignId.Value,
                cancellationToken)) return [];
        var campaignQuery = _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters();
        campaignQuery = requestedRun is not null
            ? campaignQuery.Where(x => x.Id == requestedRun.CertificationCampaignId)
            : requestedCampaignId.HasValue
                ? campaignQuery.Where(x => x.PublicId == requestedCampaignId.Value)
                : requestedRunId.HasValue
                    ? campaignQuery.Where(x => false)
                    : ApplyCreatedRange(campaignQuery, dateFrom, dateTo);
        var campaigns = window?.Campaigns ?? await campaignQuery.OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var campaignIds = campaigns.Select(x => x.Id).ToHashSet();

        var itemQuery = _db.CertificationItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (window is not null) itemQuery = itemQuery.Where(item => window.ItemIds.Contains(item.Id));
        if (requestedRun is not null)
        {
            itemQuery = itemQuery.Where(x => x.CertificationCampaignRunId == requestedRun.Id);
        }
        else if (requestedRunId.HasValue)
        {
            itemQuery = itemQuery.Where(x => false);
        }
        else if (campaignIds.Count > 0)
        {
            itemQuery = itemQuery.Where(x => campaignIds.Contains(x.CertificationCampaignId));
        }
        else if (!requestedCampaignId.HasValue)
        {
            itemQuery = ApplyCreatedRange(itemQuery, dateFrom, dateTo);
        }
        else itemQuery = itemQuery.Where(x => false);
        var items = await itemQuery.OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var itemIds = items.Select(x => x.Id).ToHashSet();
        var runIds = items.Select(x => x.CertificationCampaignRunId).ToHashSet();
        if (requestedRun is not null)
        {
            runIds.Add(requestedRun.Id);
        }
        var runs = window?.Runs ?? await _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => runIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var evidenceSourceNamesByRun = window?.SourceNames ?? runs.ToDictionary(
            x => x.Key,
            x => CertificationEvidenceSourceNames(x.Value.EvidenceSourcesJson));
        var certificationEvidenceSourcesByRun = runs.ToDictionary(
            x => x.Key,
            x => ParseCertificationSnapshot<List<SATAxis.Application.Connectors.CertificationEvidenceSourceResult>>(x.Value.EvidenceSourcesJson) ?? []);
        var scopeSnapshotsByRun = runs.ToDictionary(
            x => x.Key,
            x => ParseCertificationReportScope(x.Value.ScopeSnapshotJson));
        var evidenceAvailabilityByRun = runs.ToDictionary(
            x => x.Key,
            x => ParseCertificationEvidenceAvailability(x.Value.EvidenceSourcesJson));

        var deviationQuery = ApplyCreatedRange(_db.AccessDeviations.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo);
        if (window is not null) deviationQuery = deviationQuery.Where(deviation => window.DeviationIds.Contains(deviation.Id));
        var accessDeviations = await deviationQuery
            .Where(x => (x.CertificationCampaignId != null && campaignIds.Contains(x.CertificationCampaignId.Value)) || (x.CertificationItemId != null && itemIds.Contains(x.CertificationItemId.Value)))
            .Select(deviation => new AccessDeviation { Id = deviation.Id, CertificationItemId = deviation.CertificationItemId,
                PersonId = deviation.PersonId, AccountId = deviation.AccountId, BusinessApplicationId = deviation.BusinessApplicationId,
                TechnicalPlatformId = deviation.TechnicalPlatformId, TechnicalPermissionId = deviation.TechnicalPermissionId,
                DeviationType = deviation.DeviationType, Severity = deviation.Severity, RecommendedAction = deviation.RecommendedAction,
                Description = deviation.Description, CreatedAt = deviation.CreatedAt })
            .ToListAsync(cancellationToken);
        var remediationQuery = ApplyCreatedRange(_db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo);
        if (window is not null) remediationQuery = remediationQuery.Where(task => window.RemediationIds.Contains(task.Id));
        var accessRemediationTasks = await remediationQuery
            .Where(x => (x.CertificationCampaignId != null && campaignIds.Contains(x.CertificationCampaignId.Value)) || (x.CertificationItemId != null && itemIds.Contains(x.CertificationItemId.Value)))
            .Select(task => new AccessRemediationTask { Id = task.Id, CertificationItemId = task.CertificationItemId, PersonId = task.PersonId,
                AccountId = task.AccountId, BusinessApplicationId = task.BusinessApplicationId, TechnicalPlatformId = task.TechnicalPlatformId,
                TechnicalPermissionId = task.TechnicalPermissionId, Comment = task.Comment, RecommendedAction = task.RecommendedAction,
                Status = task.Status, EvidenceReference = task.EvidenceReference, CreatedAt = task.CreatedAt })
            .ToListAsync(cancellationToken);

        var personIds = items.Select(x => x.PersonId).Concat(accessDeviations.Select(x => x.PersonId)).Concat(accessRemediationTasks.Select(x => x.PersonId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accountIds = items.Select(x => x.AccountId).Concat(accessDeviations.Select(x => x.AccountId)).Concat(accessRemediationTasks.Select(x => x.AccountId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var appIds = items.Select(x => x.BusinessApplicationId).Concat(accessDeviations.Select(x => x.BusinessApplicationId)).Concat(accessRemediationTasks.Select(x => x.BusinessApplicationId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var technicalPlatformIds = items.Select(x => x.TechnicalPlatformId).Concat(accessDeviations.Select(x => x.TechnicalPlatformId)).Concat(accessRemediationTasks.Select(x => x.TechnicalPlatformId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var roleIds = items.Select(x => x.TechnicalRoleId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var permissionIds = items.Select(x => x.TechnicalPermissionId).Concat(accessDeviations.Select(x => x.TechnicalPermissionId)).Concat(accessRemediationTasks.Select(x => x.TechnicalPermissionId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        foreach (var snapshot in scopeSnapshotsByRun.Values)
        {
            foreach (var context in snapshot.PersonContexts)
            {
                personIds.Add(context.PersonId);
            }
        }

        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        foreach (var account in accounts.Values.Where(x => x.PersonId.HasValue))
        {
            personIds.Add(account.PersonId!.Value);
        }
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var apps = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => appIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissionConnectorIds = permissions.Values.Select(x => x.ConnectorId).Distinct().ToArray();
        var permissionConnectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => permissionConnectorIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var byCampaign = campaigns.ToDictionary(x => x.Id);
        var deviationsByItem = accessDeviations.Where(x => x.CertificationItemId.HasValue)
            .GroupBy(x => x.CertificationItemId!.Value)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First());
        var remediationsByItem = accessRemediationTasks.Where(x => x.CertificationItemId.HasValue)
            .GroupBy(x => x.CertificationItemId!.Value)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First());
        var rows = new List<Dictionary<string, string>>();
        var coveredPersonApplications = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            byCampaign.TryGetValue(item.CertificationCampaignId, out var campaign);
            var run = runs.TryGetValue(item.CertificationCampaignRunId, out var runValue) ? runValue : null;
            var evidenceSourceNames = evidenceSourceNamesByRun.TryGetValue(item.CertificationCampaignRunId, out var sourceNames)
                    ? sourceNames
                    : string.Empty;
            deviationsByItem.TryGetValue(item.Id, out var deviation);
            remediationsByItem.TryGetValue(item.Id, out var remediation);
            var account = item.AccountId.HasValue && accounts.TryGetValue(item.AccountId.Value, out var accountValue) ? accountValue : null;
            var personId = item.PersonId ?? deviation?.PersonId ?? remediation?.PersonId ?? account?.PersonId;
            var person = personId.HasValue && persons.TryGetValue(personId.Value, out var personValue) ? personValue : null;
            var appId = item.BusinessApplicationId ?? deviation?.BusinessApplicationId ?? remediation?.BusinessApplicationId;
            var technicalPlatformId = item.TechnicalPlatformId ?? deviation?.TechnicalPlatformId ?? remediation?.TechnicalPlatformId;
            var renderedPerson = personId.HasValue ? window?.People.GetValueOrDefault((item.CertificationCampaignRunId, personId.Value)) : null;
            var renderedApplication = appId.HasValue ? window?.Applications.GetValueOrDefault((item.CertificationCampaignRunId, appId.Value, technicalPlatformId)) : null;
            var scopeSnapshot = scopeSnapshotsByRun.TryGetValue(item.CertificationCampaignRunId, out var snapshotValue)
                ? snapshotValue
                : null;
            var personContext = personId.HasValue
                ? scopeSnapshot?.PersonContexts.FirstOrDefault(x => x.PersonId == personId.Value)
                : null;
            var scopeApplication = appId.HasValue
                ? scopeSnapshot?.TechnicalScopeApplications.FirstOrDefault(x =>
                    x.BusinessApplicationId == appId.Value
                    && (!technicalPlatformId.HasValue || x.TechnicalPlatformId == technicalPlatformId.Value))
                : null;
            var app = appId.HasValue && apps.TryGetValue(appId.Value, out var appValue) ? appValue : null;
            var technicalPlatform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatformValue) ? technicalPlatformValue : null;
            var role = item.TechnicalRoleId.HasValue && roles.TryGetValue(item.TechnicalRoleId.Value, out var roleValue) ? roleValue : null;
            var permission = item.TechnicalPermissionId.HasValue && permissions.TryGetValue(item.TechnicalPermissionId.Value, out var permissionValue) ? permissionValue : null;
            var connector = permission is not null && permissionConnectors.TryGetValue(permission.ConnectorId, out var connectorValue) ? connectorValue : null;
            var fulfillmentTarget = ParseCertificationSnapshot<CertificationFulfillmentTargetSnapshot>(item.FulfillmentTargetSnapshotJson);
            var effectiveCapabilities = ParseCertificationSnapshot<List<CertificationEffectiveCapabilitySnapshot>>(item.EffectiveCapabilitiesSnapshotJson)
                                        ?? new List<CertificationEffectiveCapabilitySnapshot>();
            var roleResolutions = ParseCertificationSnapshot<List<CertificationTechnicalRoleResolutionSnapshot>>(item.TechnicalRoleResolutionSnapshotJson)
                                  ?? new List<CertificationTechnicalRoleResolutionSnapshot>();
            var projectedEvaluation = window is null ? CertificationEvaluationProjector.Project(item,
                certificationEvidenceSourcesByRun.GetValueOrDefault(item.CertificationCampaignRunId) ?? [])
                : CertificationEvaluationProjector.ProjectWithSourceAvailability(item,
                    connectorId => window.SourceAvailability.GetValueOrDefault((item.CertificationCampaignRunId, connectorId)));
            var evaluationReasonCode = projectedEvaluation.EvaluationReasonCode;
            var recipientResolution = projectedEvaluation.RecipientResolution;
            var requestedRoles = roleResolutions
                .Select(x => FirstText(x.RootRoleName, x.RootRoleCode))
                .Where(x => !string.IsNullOrWhiteSpace(x) && x != "—")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var materializationModes = roleResolutions
                .SelectMany(x => x.RoleOperations ?? Array.Empty<CertificationTechnicalRoleOperationSnapshot>())
                .Select(x => CertificationMaterializationModeLabel(x.MaterializationMode))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var result = TranslateCertificationComparisonResult(item.AccessComparisonResult);
            var notEvaluable = item.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable;
            var hasDeviation = deviation is not null;
            var recipientCoverageIncomplete = evaluationReasonCode is CertificationEvaluationReasonCodes.MissingRecipientAccount
                or CertificationEvaluationReasonCodes.AmbiguousRecipientAccount
                or CertificationEvaluationReasonCodes.MissingApplicationConnector;
            var coverageReason = evaluationReasonCode switch
            {
                CertificationEvaluationReasonCodes.MissingRecipientAccount => "Cuenta receptora sin resolver",
                CertificationEvaluationReasonCodes.AmbiguousRecipientAccount => "Cuenta receptora ambigua",
                CertificationEvaluationReasonCodes.MissingApplicationConnector => "Vinculación Aplicación-Conector inexistente",
                CertificationEvaluationReasonCodes.MissingSourceEvidence => "Fuente de evidencia incompleta",
                CertificationEvaluationReasonCodes.ExternalAccountNotIdentified => "Cuenta externa no identificada",
                CertificationEvaluationReasonCodes.UnknownComparisonResult => "Resultado de comparación desconocido",
                _ => "—"
            };
            var recommendedAction = evaluationReasonCode switch
            {
                CertificationEvaluationReasonCodes.MissingRecipientAccount => "Resolver la Cuenta receptora exacta de la Aplicación y el Conector",
                CertificationEvaluationReasonCodes.AmbiguousRecipientAccount => "Seleccionar explícitamente una única Cuenta receptora para la Aplicación y el Conector",
                CertificationEvaluationReasonCodes.MissingApplicationConnector => "Configurar la vinculación exacta entre la Aplicación y el Conector",
                CertificationEvaluationReasonCodes.ExternalAccountNotIdentified => "Verificar la Cuenta receptora y el ámbito del Conector, identificar la Cuenta externa y volver a certificar sus accesos",
                _ when notEvaluable => "Reintentar la fuente de evidencia fallida",
                _ => remediation?.RecommendedAction ?? deviation?.RecommendedAction ?? item.EvaluationExplanation
            };
            var finding = notEvaluable
                ? coverageReason == "—" ? "Acceso no evaluable" : coverageReason
                : hasDeviation ? FindingLabel(deviation?.DeviationType, item.AccessComparisonResult) : "Correcto";
            var parsed = SplitOperationalDescription(deviation?.Description ?? remediation?.Comment);
            var parsedPerson = parsed.ElementAtOrDefault(0);
            var parsedApplication = parsed.ElementAtOrDefault(1);
            var parsedAccess = parsed.ElementAtOrDefault(2);
            var parsedFinding = parsed.ElementAtOrDefault(3);
            var accessName = FirstText(fulfillmentTarget?.Name, role?.Name, permission?.Name, parsedAccess, "Acceso operativo evaluado");
            var targetKind = FirstText(fulfillmentTarget?.TargetKind, item.AccessKind);
            var targetCode = FirstText(fulfillmentTarget?.Code, item.AccessCode, role?.Code, permission?.Code, "—");
            var capabilityNames = effectiveCapabilities
                .Select(x => $"{FirstText(x.Name, x.Code)} [{x.Code}]")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var hierarchyPaths = CertificationHierarchyPaths(personContext);
            if (run is not null && personId.HasValue)
            {
                coveredPersonApplications.Add(CertificationCoverageKey(run.Id, personId.Value, appId, technicalPlatformId));
            }
            rows.Add(new Dictionary<string, string>
            {
                ["__sort_id"] = $"item:{item.Id:D20}",
                ["__cert_item_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
                ["__cert_run_id"] = item.CertificationCampaignRunId.ToString(CultureInfo.InvariantCulture),
                ["__cert_phase"] = "0", ["__cert_created_at"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                ["estado"] = StatusLabel(run?.Status),
                ["campaña"] = campaign?.Name ?? "Certificación de accesos",
                ["campaignName"] = campaign?.Name ?? "Certificación de accesos",
                ["campaign_id"] = campaign?.PublicId.ToString() ?? "—",
                ["campaignId"] = campaign?.PublicId.ToString() ?? "—",
                ["runId"] = run?.PublicId.ToString() ?? "—",
                ["run_id"] = run?.PublicId.ToString() ?? "—",
                ["fuentes_ejecucion"] = evidenceSourceNames,
                ["codigo_campaña"] = campaign?.Code ?? "—",
                ["item"] = item.SequenceNumber.ToString(),
                ["tipo_fila"] = personId.HasValue
                    ? recipientCoverageIncomplete
                        ? "Cobertura de Cuenta receptora incompleta"
                        : notEvaluable ? "Acceso no evaluable" : "Acceso evaluado"
                    : "Cuenta sin Identidad",
                ["persona"] = FirstText(renderedPerson?.Name ?? personContext?.PersonName, IsNamedPersonValue(PersonName(person)) ? PersonName(person) : null, parsedPerson, personId.HasValue ? "Identidad pendiente de vinculación" : "Cuenta sin Identidad"),
                ["legajo"] = FirstText(renderedPerson?.EmployeeNumber ?? personContext?.EmployeeNumber, person?.EmployeeNumber, "—"),
                ["email"] = person?.Email ?? "—",
                ["unidad_organizativa"] = renderedPerson?.Organizations ?? CertificationOrganizationPaths(personContext),
                ["puesto_laboral"] = renderedPerson?.PrimaryPosition ?? CertificationPrimaryPositionName(personContext),
                ["posiciones_laborales"] = renderedPerson?.Positions ?? CertificationPositionNames(personContext),
                ["roles_laborales"] = renderedPerson?.LaborRoles ?? CertificationLaborRoleNames(personContext),
                ["jerarquias_organizativas"] = renderedPerson?.Hierarchies ?? string.Join("\u001F", hierarchyPaths),
                ["cuenta"] = FirstText(account?.Username, recipientResolution?.AccountName, recipientCoverageIncomplete ? "Sin Cuenta receptora" : null, "—"),
                ["conector"] = FirstText(fulfillmentTarget?.QueryOperation?.ConnectorName, connector?.Name, recipientResolution?.ConnectorName, fulfillmentTarget?.QueryOperation?.ConnectorCode, connector?.Code, recipientResolution?.ConnectorCode, "—"),
                ["origen_acceso"] = FirstText(fulfillmentTarget?.QueryOperation?.ConnectorName, connector?.Name, recipientResolution?.ConnectorName, fulfillmentTarget?.QueryOperation?.ConnectorCode, connector?.Code, recipientResolution?.ConnectorCode, "—"),
                ["plataforma_tecnica"] = FirstText(renderedApplication?.PlatformName ?? scopeApplication?.TechnicalPlatformName, technicalPlatform?.Name, "—"),
                ["aplicacion"] = FirstText(renderedApplication?.Name ?? scopeApplication?.ApplicationName, app?.Name, recipientResolution?.BusinessApplicationName, parsedApplication, "—"),
                ["acceso"] = accessName,
                ["rol_permiso"] = accessName,
                ["tipo_acceso"] = CertificationTargetKindLabel(targetKind),
                ["tipo_objetivo"] = CertificationTargetKindLabel(targetKind),
                ["codigo_objetivo"] = targetCode,
                ["objetivo_certificable"] = accessName,
                ["modo_materializacion"] = materializationModes.Length == 0 ? "No aplica" : string.Join(" · ", materializationModes),
                ["alcance_consulta"] = CertificationTargetScopeLabel(fulfillmentTarget?.QueryOperation?.TargetScope),
                ["rol_solicitado"] = requestedRoles.Length == 0 ? "Asignación directa" : string.Join(" · ", requestedRoles),
                ["cantidad_cuentas_evaluadas"] = item.AccountId.HasValue ? "1" : "0",
                ["cantidad_capacidades_efectivas"] = effectiveCapabilities.Count.ToString(),
                ["capacidades_efectivas"] = capabilityNames.Length == 0 ? "Sin capacidades derivadas" : string.Join("\u001F", capabilityNames),
                ["estado_evidencia"] = notEvaluable && !recipientCoverageIncomplete ? "Incompleta" : "Disponible",
                ["motivo_cobertura"] = coverageReason,
                ["version_evaluacion"] = item.EvaluationVersion,
                [ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey] = item.EffectiveCapabilitiesSnapshotJson,
                ["resultado"] = result,
                ["resultado_codigo"] = item.AccessComparisonResult,
                ["hallazgo"] = FirstText(finding, parsedFinding, "Correcto"),
                ["severidad"] = notEvaluable ? "—" : SeverityLabel(deviation?.Severity ?? item.Criticality),
                ["estado_tecnico"] = result,
                ["accion_recomendada"] = recommendedAction,
                ["estado_remediacion"] = remediation is null ? "Sin remediación" : TranslateRemediationStatus(remediation.Status),
                ["evidencia"] = remediation?.EvidenceReference ?? item.EvidencePackageItemReference,
                ["inicio_ejecucion"] = FormatDate(run?.StartedAt),
                ["fin_ejecucion"] = FormatDate(run?.FinishedAt),
                ["creado"] = FormatDate(item.CreatedAt)
            });
        }

        if (window is not null) return rows.Where(HasUsefulCertificationRow).ToList();

        foreach (var (runId, run) in runs)
        {
            if (!scopeSnapshotsByRun.TryGetValue(runId, out var scopeSnapshot))
            {
                continue;
            }
            byCampaign.TryGetValue(run.CertificationCampaignId, out var campaign);
            evidenceAvailabilityByRun.TryGetValue(runId, out var evidenceAvailability);
            evidenceAvailability ??= new Dictionary<Guid, bool>();
            var evidenceSourceNames = evidenceSourceNamesByRun.GetValueOrDefault(runId, string.Empty);

            IEnumerable<CertificationReportScopeApplication> scopedApplications = scopeSnapshot.TechnicalScopeApplications;
            if (!scopeSnapshot.TechnicalScopeApplications.Any()
                && !items.Any(item => item.CertificationCampaignRunId == runId))
            {
                scopedApplications = new List<CertificationReportScopeApplication>
                {
                    new()
                    {
                        TechnicalPlatformName = "—",
                        ApplicationName = "—",
                        ConnectorIds = evidenceAvailability.Keys.ToList()
                    }
                };
            }
            foreach (var application in scopedApplications)
            {
                foreach (var personContext in scopeSnapshot.PersonContexts)
                {
                    var coverageKey = CertificationCoverageKey(
                        runId,
                        personContext.PersonId,
                        application.BusinessApplicationId,
                        application.TechnicalPlatformId);
                    if (coveredPersonApplications.Contains(coverageKey))
                    {
                        continue;
                    }

                    var evidenceAvailable = application.ConnectorIds.Count > 0
                        && application.ConnectorIds.All(connectorId =>
                            evidenceAvailability.TryGetValue(connectorId, out var available) && available);
                    var hierarchyPaths = CertificationHierarchyPaths(personContext);
                    rows.Add(new Dictionary<string, string>
                    {
                        ["__sort_id"] = $"coverage:{run.Id:D20}:{personContext.PersonId:D20}:{application.BusinessApplicationId:D20}:{application.TechnicalPlatformId:D20}",
                        ["estado"] = StatusLabel(run.Status),
                        ["campaña"] = campaign?.Name ?? "Certificación de accesos",
                        ["campaignName"] = campaign?.Name ?? "Certificación de accesos",
                        ["campaign_id"] = campaign?.PublicId.ToString() ?? "—",
                        ["campaignId"] = campaign?.PublicId.ToString() ?? "—",
                        ["runId"] = run.PublicId.ToString(),
                        ["run_id"] = run.PublicId.ToString(),
                        ["fuentes_ejecucion"] = evidenceSourceNames,
                        ["codigo_campaña"] = campaign?.Code ?? "—",
                        ["item"] = "—",
                        ["tipo_fila"] = "Cobertura sin accesos aplicables",
                        ["persona"] = personContext.PersonName,
                        ["legajo"] = FirstText(personContext.EmployeeNumber, "—"),
                        ["email"] = "—",
                        ["unidad_organizativa"] = CertificationOrganizationPaths(personContext),
                        ["puesto_laboral"] = CertificationPrimaryPositionName(personContext),
                        ["posiciones_laborales"] = CertificationPositionNames(personContext),
                        ["roles_laborales"] = CertificationLaborRoleNames(personContext),
                        ["jerarquias_organizativas"] = string.Join("\u001F", hierarchyPaths),
                        ["cuenta"] = "—",
                        ["conector"] = "—",
                        ["origen_acceso"] = "—",
                        ["plataforma_tecnica"] = application.TechnicalPlatformName,
                        ["aplicacion"] = application.ApplicationName,
                        ["acceso"] = "Sin accesos aplicables",
                        ["rol_permiso"] = "Sin accesos aplicables",
                        ["tipo_acceso"] = "Cobertura",
                        ["tipo_objetivo"] = "Sin objetivo aplicable",
                        ["codigo_objetivo"] = "—",
                        ["objetivo_certificable"] = "Sin accesos aplicables",
                        ["modo_materializacion"] = "No aplica",
                        ["alcance_consulta"] = "No aplica",
                        ["rol_solicitado"] = "No aplica",
                        ["cantidad_cuentas_evaluadas"] = "0",
                        ["cantidad_capacidades_efectivas"] = "0",
                        ["capacidades_efectivas"] = "Sin capacidades derivadas",
                        ["estado_evidencia"] = evidenceAvailable ? "Disponible" : "Incompleta",
                        ["motivo_cobertura"] = evidenceAvailable ? "—" : "Fuente de evidencia incompleta",
                        ["version_evaluacion"] = run.EvaluationVersion,
                        [ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey] = "[]",
                        ["resultado"] = evidenceAvailable ? "Sin accesos aplicables" : "No evaluable por falta de evidencia",
                        ["resultado_codigo"] = evidenceAvailable
                            ? CertificationAccessComparisonResults.NotApplicable
                            : CertificationAccessComparisonResults.NotEvaluable,
                        ["hallazgo"] = evidenceAvailable ? "Sin desvíos" : "Evidencia incompleta",
                        ["severidad"] = "—",
                        ["estado_tecnico"] = evidenceAvailable ? "Sin accesos aplicables" : "No evaluable por falta de evidencia",
                        ["accion_recomendada"] = evidenceAvailable ? "No requiere acción" : "Reintentar la fuente de evidencia fallida",
                        ["estado_remediacion"] = "Sin remediación",
                        ["evidencia"] = evidenceAvailable ? "Ausencia de acceso confirmada por las fuentes asociadas" : "—",
                        ["finalizacion_tecnica"] = FormatDate(run.FinishedAt),
                        ["inicio_ejecucion"] = FormatDate(run.StartedAt),
                        ["fin_ejecucion"] = FormatDate(run.FinishedAt),
                        ["creado"] = FormatDate(run.CreatedAt)
                    });
                }
            }
        }

        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "CERT_CAMPAIGN_RESULTS").Where(HasUsefulCertificationRow), filters, limit, "CERT_CAMPAIGN_RESULTS");
    }

    private async Task<List<Dictionary<string, string>>> BuildRemediationRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedCampaignId = TryGuidFilter(filters, "campaignId", "certificationCampaignId");
        var taskQuery = _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (selectedIds is not null) taskQuery = taskQuery.Where(task => selectedIds.Contains(task.Id));
        if (requestedCampaignId.HasValue)
        {
            var campaignInternalId = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.PublicId == requestedCampaignId.Value)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            taskQuery = campaignInternalId.HasValue ? taskQuery.Where(x => x.CertificationCampaignId == campaignInternalId.Value) : taskQuery.Where(x => false);
        }
        else
        {
            taskQuery = ApplyCreatedRange(taskQuery, dateFrom, dateTo);
        }
        var tasks = await taskQuery.OrderByDescending(x => x.CreatedAt).Select(task => new AccessRemediationTask
        {
            Id = task.Id, TaskNumber = task.TaskNumber, CertificationCampaignId = task.CertificationCampaignId,
            CertificationItemId = task.CertificationItemId, AccessDeviationId = task.AccessDeviationId,
            PersonId = task.PersonId, AccountId = task.AccountId, BusinessApplicationId = task.BusinessApplicationId,
            TechnicalPlatformId = task.TechnicalPlatformId, TechnicalRoleId = task.TechnicalRoleId, TechnicalPermissionId = task.TechnicalPermissionId,
            Comment = task.Comment, RecommendedAction = task.RecommendedAction, Status = task.Status,
            ResultSummary = task.ResultSummary, EvidenceReference = task.EvidenceReference, DueDate = task.DueDate, CreatedAt = task.CreatedAt
        }).ToListAsync(cancellationToken);
        var campaignIds = tasks.Select(x => x.CertificationCampaignId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var itemIds = tasks.Select(x => x.CertificationItemId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var deviationIds = tasks.Select(x => x.AccessDeviationId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var campaigns = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters().Where(x => campaignIds.Contains(x.Id))
            .Select(campaign => new CertificationCampaign { Id = campaign.Id, PublicId = campaign.PublicId, Name = campaign.Name }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var items = await _db.CertificationItems.AsNoTracking().IgnoreQueryFilters().Where(x => itemIds.Contains(x.Id))
            .Select(item => new CertificationItem { Id = item.Id, PersonId = item.PersonId, AccountId = item.AccountId, BusinessApplicationId = item.BusinessApplicationId,
                TechnicalPlatformId = item.TechnicalPlatformId, TechnicalRoleId = item.TechnicalRoleId, TechnicalPermissionId = item.TechnicalPermissionId }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var accessDeviations = await _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters().Where(x => deviationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var personIds = tasks.Select(x => x.PersonId).Concat(items.Values.Select(x => x.PersonId)).Concat(accessDeviations.Values.Select(x => x.PersonId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accountIds = tasks.Select(x => x.AccountId).Concat(items.Values.Select(x => x.AccountId)).Concat(accessDeviations.Values.Select(x => x.AccountId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var appIds = tasks.Select(x => x.BusinessApplicationId).Concat(items.Values.Select(x => x.BusinessApplicationId)).Concat(accessDeviations.Values.Select(x => x.BusinessApplicationId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var technicalPlatformIds = tasks.Select(x => x.TechnicalPlatformId).Concat(items.Values.Select(x => x.TechnicalPlatformId)).Concat(accessDeviations.Values.Select(x => x.TechnicalPlatformId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var permissionIds = tasks.Select(x => x.TechnicalPermissionId).Concat(items.Values.Select(x => x.TechnicalPermissionId)).Concat(accessDeviations.Values.Select(x => x.TechnicalPermissionId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var roleIds = tasks.Select(x => x.TechnicalRoleId)
            .Concat(items.Values.Select(x => x.TechnicalRoleId))
            .Concat(accessDeviations.Values.Select(x => x.TechnicalRoleId))
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToHashSet();
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        foreach (var account in accounts.Values.Where(x => x.PersonId.HasValue))
        {
            personIds.Add(account.PersonId!.Value);
        }
        foreach (var account in accounts.Values)
        {
            technicalPlatformIds.Add(account.TechnicalPlatformId);
        }
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var apps = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => appIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        var rows = tasks.Select(task =>
        {
            var campaign = task.CertificationCampaignId.HasValue && campaigns.TryGetValue(task.CertificationCampaignId.Value, out var campaignValue) ? campaignValue : null;
            var item = task.CertificationItemId.HasValue && items.TryGetValue(task.CertificationItemId.Value, out var itemValue) ? itemValue : null;
            var deviation = task.AccessDeviationId.HasValue && accessDeviations.TryGetValue(task.AccessDeviationId.Value, out var deviationValue) ? deviationValue : null;
            var account = task.AccountId.HasValue && accounts.TryGetValue(task.AccountId.Value, out var accountValue) ? accountValue : item?.AccountId is long itemAccountId && accounts.TryGetValue(itemAccountId, out var itemAccountValue) ? itemAccountValue : null;
            var personId = task.PersonId ?? item?.PersonId ?? deviation?.PersonId ?? account?.PersonId;
            var person = personId.HasValue && persons.TryGetValue(personId.Value, out var personValue) ? personValue : null;
            var appId = task.BusinessApplicationId ?? item?.BusinessApplicationId ?? deviation?.BusinessApplicationId;
            var technicalPlatformId = task.TechnicalPlatformId ?? item?.TechnicalPlatformId ?? deviation?.TechnicalPlatformId ?? account?.TechnicalPlatformId;
            var app = appId.HasValue && apps.TryGetValue(appId.Value, out var appValue) ? appValue : null;
            var technicalPlatform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatformValue) ? technicalPlatformValue : null;
            var technicalRoleId = task.TechnicalRoleId ?? item?.TechnicalRoleId ?? deviation?.TechnicalRoleId;
            var role = technicalRoleId.HasValue && roles.TryGetValue(technicalRoleId.Value, out var roleValue) ? roleValue : null;
            var technicalPermissionId = task.TechnicalPermissionId ?? item?.TechnicalPermissionId ?? deviation?.TechnicalPermissionId;
            var permission = technicalPermissionId.HasValue && permissions.TryGetValue(technicalPermissionId.Value, out var permissionValue) ? permissionValue : null;
            var parsed = SplitOperationalDescription(task.Comment ?? deviation?.Description);
            var parsedPerson = parsed.ElementAtOrDefault(0);
            var parsedApplication = parsed.ElementAtOrDefault(1);
            var parsedAccess = parsed.ElementAtOrDefault(2);
            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"{task.Id:D20}",
                ["__default_date"] = task.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                ["remediacion"] = task.TaskNumber,
                ["certificacion"] = campaign?.Name ?? "Certificación de accesos",
                ["campaña"] = campaign?.Name ?? "Certificación de accesos",
                ["campaignName"] = campaign?.Name ?? "Certificación de accesos",
                ["campaign_id"] = campaign?.PublicId.ToString() ?? "—",
                ["campaignId"] = campaign?.PublicId.ToString() ?? "—",
                ["persona"] = FirstText(IsNamedPersonValue(PersonName(person)) ? PersonName(person) : null, parsedPerson, "Identidad pendiente de vinculación"),
                ["legajo"] = person?.EmployeeNumber ?? "—",
                ["cuenta"] = account?.Username ?? "—",
                ["plataforma_tecnica"] = technicalPlatform?.Name ?? "—",
                ["aplicacion"] = FirstText(app?.Name, parsedApplication, "—"),
                ["rol_permiso"] = FirstText(role?.Name, permission?.Name, parsedAccess, "Acceso no conforme"),
                ["estado"] = TranslateRemediationStatus(task.Status),
                ["accion_recomendada"] = task.RecommendedAction,
                ["resultado"] = string.IsNullOrWhiteSpace(task.ResultSummary) ? "Pendiente" : task.ResultSummary,
                ["evidencia"] = string.IsNullOrWhiteSpace(task.EvidenceReference) ? "—" : task.EvidenceReference,
                ["responsable"] = "—",
                ["vence"] = FormatDate(task.DueDate),
                ["creado"] = FormatDate(task.CreatedAt)
            };
        }).ToList();
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "REMEDIATION").Where(HasUsefulRemediationIdentity), filters, limit, "REMEDIATION");
    }

    private async Task<List<Dictionary<string, string>>> BuildDeviationRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var query = _db.AccessDeviationDetections
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(x => x.Deviation)
            .Include(x => x.Case)
            .Where(x => !x.IsDeleted && !x.Deviation.IsDeleted && !x.Case.IsDeleted);
        if (selectedIds is not null) query = query.Where(detection => selectedIds.Contains(detection.Id));
        if (dateFrom.HasValue)
        {
            query = query.Where(x => x.DetectedAt >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            query = query.Where(x => x.DetectedAt <= dateTo.Value);
        }
        var detections = await query.OrderByDescending(x => x.DetectedAt).ThenByDescending(x => x.Id).Select(detection => new AccessDeviationDetection
        {
            Id = detection.Id, PublicId = detection.PublicId, DetectedAt = detection.DetectedAt, EvidenceAt = detection.EvidenceAt,
            OriginKey = detection.OriginKey, ComparisonResult = detection.ComparisonResult, Description = detection.Description,
            Severity = detection.Severity, CreatedAt = detection.CreatedAt,
            Case = new AccessDeviationCase { CaseNumber = detection.Case.CaseNumber, Status = detection.Case.Status, DueDate = detection.Case.DueDate },
            Deviation = new AccessDeviation { Id = detection.Deviation.Id, PersonId = detection.Deviation.PersonId,
                AccountId = detection.Deviation.AccountId, BusinessApplicationId = detection.Deviation.BusinessApplicationId,
                TechnicalPlatformId = detection.Deviation.TechnicalPlatformId, TechnicalRoleId = detection.Deviation.TechnicalRoleId,
                TechnicalPermissionId = detection.Deviation.TechnicalPermissionId, DeviationType = detection.Deviation.DeviationType,
                UpdatedAt = detection.Deviation.UpdatedAt, RecommendedAction = detection.Deviation.RecommendedAction }
        }).ToListAsync(cancellationToken);
        var accessDeviations = detections.Select(x => x.Deviation).DistinctBy(x => x.Id).ToArray();
        var personIds = accessDeviations.Select(x => x.PersonId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accountIds = accessDeviations.Select(x => x.AccountId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var appIds = accessDeviations.Select(x => x.BusinessApplicationId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var technicalPlatformIds = accessDeviations.Select(x => x.TechnicalPlatformId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var roleIds = accessDeviations.Select(x => x.TechnicalRoleId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var permissionIds = accessDeviations.Select(x => x.TechnicalPermissionId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        foreach (var account in accounts.Values.Where(x => x.PersonId.HasValue))
        {
            personIds.Add(account.PersonId!.Value);
        }
        foreach (var account in accounts.Values)
        {
            technicalPlatformIds.Add(account.TechnicalPlatformId);
        }
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var apps = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => appIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        var rows = detections.Select(detection =>
        {
            var x = detection.Deviation;
            var account = x.AccountId.HasValue && accounts.TryGetValue(x.AccountId.Value, out var accountValue) ? accountValue : null;
            var personId = x.PersonId ?? account?.PersonId;
            var person = personId.HasValue && persons.TryGetValue(personId.Value, out var personValue) ? personValue : null;
            var technicalPlatformId = x.TechnicalPlatformId ?? account?.TechnicalPlatformId;
            var appId = x.BusinessApplicationId;
            var technicalPlatform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatformValue) ? technicalPlatformValue : null;
            var app = appId.HasValue && apps.TryGetValue(appId.Value, out var appValue) ? appValue : null;
            var role = x.TechnicalRoleId.HasValue && roles.TryGetValue(x.TechnicalRoleId.Value, out var roleValue) ? roleValue : null;
            var permission = x.TechnicalPermissionId.HasValue && permissions.TryGetValue(x.TechnicalPermissionId.Value, out var permissionValue) ? permissionValue : null;
            var technicalTarget = FirstText(role?.Name, permission?.Name, "—");
            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"{detection.Id:D20}",
                ["__default_date"] = detection.DetectedAt.ToString("O", CultureInfo.InvariantCulture),
                ["deteccion"] = detection.PublicId.ToString(),
                ["detectado"] = FormatDate(detection.DetectedAt),
                ["evidencia_fecha"] = FormatDate(detection.EvidenceAt),
                ["origen"] = string.IsNullOrWhiteSpace(detection.OriginKey) ? "—" : detection.OriginKey,
                ["resultado_comparacion"] = string.IsNullOrWhiteSpace(detection.ComparisonResult) ? "—" : detection.ComparisonResult,
                ["desvio"] = detection.Case.CaseNumber,
                ["codigo"] = detection.Case.CaseNumber,
                ["persona"] = PersonName(person),
                ["legajo"] = person?.EmployeeNumber ?? "—",
                ["cuenta"] = account?.Username ?? "—",
                ["plataforma_tecnica"] = technicalPlatform?.Name ?? "—",
                ["aplicacion"] = app?.Name ?? "—",
                ["rol"] = role?.Name ?? "—",
                ["permiso"] = permission?.Name ?? "—",
                ["rol_permiso"] = technicalTarget,
                ["tipo_objetivo"] = role is not null ? "Rol Técnico" : permission is not null ? "Permiso Técnico" : "Acceso técnico",
                ["tipo"] = FindingLabel(x.DeviationType, detection.Case.Status),
                ["hallazgo"] = FindingLabel(x.DeviationType, detection.Case.Status),
                ["estado"] = TranslateAccessDeviationStatus(detection.Case.Status),
                ["severidad"] = SeverityLabel(detection.Severity),
                ["descripcion"] = detection.Description,
                ["detalle"] = detection.Description,
                ["recomendacion"] = string.IsNullOrWhiteSpace(x.RecommendedAction) ? "Solicitar justificación o regularizar acceso" : x.RecommendedAction,
                ["vencimiento"] = FormatDate(detection.Case.DueDate),
                ["modificado"] = FormatDate(x.UpdatedAt),
                ["creado"] = FormatDate(detection.CreatedAt),
                ["evidencia"] = string.IsNullOrWhiteSpace(detection.OriginKey) ? FormatDate(detection.EvidenceAt) : $"{detection.OriginKey} · {FormatDate(detection.EvidenceAt)}"
            };
        }).ToList();
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "CERT_DEVIATIONS"), filters, limit, "CERT_DEVIATIONS");
    }

    private async Task<List<Dictionary<string, string>>> BuildSoDRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var query = _db.SoDViolations.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (dateFrom.HasValue)
        {
            query = query.Where(x => x.DetectedAt >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            query = query.Where(x => x.DetectedAt <= dateTo.Value);
        }
        var violations = await query.OrderByDescending(x => x.DetectedAt).ToListAsync(cancellationToken);
        if (violations.Count == 0)
        {
            return [];
        }

        var ruleIds = violations.Select(x => x.SoDRuleId).ToHashSet();
        var personIds = violations.Select(x => x.PersonId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accountIds = violations.Select(x => x.AccountId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var technicalPlatformIds = violations.Select(x => x.TechnicalPlatformId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var appIds = violations.Select(x => x.BusinessApplicationId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var rules = await _db.SoDRules.AsNoTracking().IgnoreQueryFilters().Where(x => ruleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        foreach (var rule in rules.Values)
        {
            if (rule.TechnicalPlatformId.HasValue) technicalPlatformIds.Add(rule.TechnicalPlatformId.Value);
            if (rule.BusinessApplicationId.HasValue) appIds.Add(rule.BusinessApplicationId.Value);
        }
        var roleIds = rules.Values.SelectMany(x => new[] { x.FirstTechnicalRoleId, x.SecondTechnicalRoleId }).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();

        var permissionIds = rules.Values.SelectMany(x => new[] { x.FirstTechnicalPermissionId, x.SecondTechnicalPermissionId }).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        foreach (var account in accounts.Values.Where(x => x.PersonId.HasValue))
        {
            personIds.Add(account.PersonId!.Value);
        }
        foreach (var account in accounts.Values)
        {
            technicalPlatformIds.Add(account.TechnicalPlatformId);
        }
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var apps = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => appIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        var rows = violations.Select(x =>
        {
            rules.TryGetValue(x.SoDRuleId, out var rule);
            var account = x.AccountId.HasValue && accounts.TryGetValue(x.AccountId.Value, out var accountValue) ? accountValue : null;
            var personId = x.PersonId ?? account?.PersonId;
            var person = personId.HasValue && persons.TryGetValue(personId.Value, out var personValue) ? personValue : null;
            var technicalPlatformId = x.TechnicalPlatformId ?? rule?.TechnicalPlatformId ?? account?.TechnicalPlatformId;
            var appId = x.BusinessApplicationId ?? rule?.BusinessApplicationId;
            var technicalPlatform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatformValue) ? technicalPlatformValue : null;
            var app = appId.HasValue && apps.TryGetValue(appId.Value, out var appValue) ? appValue : null;
            var roleA = rule?.FirstTechnicalRoleId is long firstTechnicalRoleId && roles.TryGetValue(firstTechnicalRoleId, out var roleAValue) ? roleAValue.Name : null;
            var roleB = rule?.SecondTechnicalRoleId is long secondTechnicalRoleId && roles.TryGetValue(secondTechnicalRoleId, out var roleBValue) ? roleBValue.Name : null;
            var permA = rule?.FirstTechnicalPermissionId is long permAId && permissions.TryGetValue(permAId, out var permAValue) ? permAValue.Name : null;
            var permB = rule?.SecondTechnicalPermissionId is long permBId && permissions.TryGetValue(permBId, out var permBValue) ? permBValue.Name : null;
            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"{x.Id:D20}",
                ["conflicto"] = $"SOD-{x.Id:0000}",
                ["regla"] = rule?.Name ?? rule?.Code ?? "Regla SoD",
                ["codigo"] = rule?.Code ?? $"SOD-{x.Id:0000}",
                ["persona"] = PersonName(person),
                ["legajo"] = person?.EmployeeNumber ?? "—",
                ["cuenta"] = account?.Username ?? "—",
                ["plataforma_tecnica"] = technicalPlatform?.Name ?? "—",
                ["aplicacion"] = app?.Name ?? "—",
                ["acceso_a"] = roleA ?? permA ?? "Acceso A",
                ["acceso_b"] = roleB ?? permB ?? "Acceso B",
                ["tipo_conflicto"] = rule?.IncompatibilityType ?? "Conflicto de segregación",
                ["estado"] = TranslateAccessDeviationStatus(x.Status),
                ["severidad"] = SeverityLabel(x.Severity),
                ["detalle"] = string.IsNullOrWhiteSpace(x.Details) ? rule?.Description ?? "Combinación de accesos incompatibles" : x.Details,
                ["recomendacion"] = "Remover uno de los accesos incompatibles o registrar excepción aprobada",
                ["detectado"] = FormatDate(x.DetectedAt)
            };
        }).ToList();
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "SOD_CONFLICTS"), filters, limit, "SOD_CONFLICTS");
    }

    private async Task<List<Dictionary<string, string>>> BuildAuditRowsAsync(
        string code,
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null,
        bool includeDetails = true
    )
    {
        var query = _db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (selectedIds is not null) query = query.Where(x => selectedIds.Contains(x.Id));
        if (code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase))
            query = AuditLogApplicationService.ApplyBusinessVisibility(query, includeTechnical: false);
        if (dateFrom.HasValue)
        {
            query = query.Where(x => x.Timestamp >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            query = query.Where(x => x.Timestamp <= dateTo.Value);
        }
        var rowsSource = await query.OrderByDescending(x => x.Timestamp).ToListAsync(cancellationToken);
        if (code.Contains("LOGIN"))
        {
            rowsSource = rowsSource.Where(x => ContainsAny(x.Action, "login", "auth", "sesion", "sesión") || ContainsAny(x.EventType, "login", "auth") || ContainsAny(x.Category, "login", "auth")).ToList();
        }

        var reasonContexts = rowsSource.ToDictionary(x => x.Id,
            x => OperationReasonContextStorage.Read(x.OperationReasonContextJson));
        var reasonActorIds = reasonContexts.Values.Where(x => x is not null)
            .SelectMany(x => new[] { x!.InitiatorUserId, x.AuthorUserId })
            .Where(x => x.HasValue).Select(x => x!.Value);
        var actorProfiles = await ReportUserPresentation.ReadAsync(_db,
            publicIds: rowsSource.Where(x => x.SysUserPublicId.HasValue).Select(x => x.SysUserPublicId!.Value)
                .Concat(reasonActorIds).Distinct(),
            usernames: rowsSource.Where(x => !x.SysUserPublicId.HasValue).Select(x => x.Username), ct: cancellationToken);
        var actorsById = actorProfiles.ToDictionary(x => x.Id);
        var actorsByUsername = actorProfiles.ToDictionary(x => x.Username, StringComparer.OrdinalIgnoreCase);

        var reportTimeZone = RequiredReportTimeZone();
        var rows = rowsSource.Select(x =>
        {
            var changeDetails = AuditChangeFormatter.Format(x, reportTimeZone);
            var recordLabel = AuditRecordIdentifierResolver.Resolve(x);
            var actor = x.SysUserPublicId.HasValue ? actorsById.GetValueOrDefault(x.SysUserPublicId.Value)
                : actorsByUsername.GetValueOrDefault(x.Username);
            var reasonContext = reasonContexts.GetValueOrDefault(x.Id);
            string ReasonActor(string kind, Guid? id) => kind switch
            {
                "System" => "SATAxis",
                "Human" when id.HasValue && actorsById.TryGetValue(id.Value, out var profile) =>
                    ReportUserPresentation.Format(profile.Username, profile.PersonName),
                "Human" => "Usuario no disponible",
                _ => "—"
            };
            var message = !string.IsNullOrWhiteSpace(x.Message)
                ? x.Message
                : !string.IsNullOrWhiteSpace(x.Justification)
                    ? x.Justification
                    : x.Result.Equals("Failed", StringComparison.OrdinalIgnoreCase)
                        ? "La operación falló sin un mensaje funcional registrado. Use la correlación técnica para soporte."
                        : "—";
            var errorCode = string.IsNullOrWhiteSpace(x.ErrorCode) ? "—" : x.ErrorCode;
            var errorDetail = x.Result.Equals("Failed", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(x.ErrorCode)
                ? $"{errorCode}: {message}"
                : "—";
            var technical = JsonSerializer.Serialize(new
            {
                x.CorrelationId,
                x.EventCode,
                x.ErrorCode,
                x.Source,
                x.EventType,
                x.HttpMethod,
                x.RequestPath,
                x.TargetEntityType,
                x.TargetEntityPublicId,
                x.OldValuesJson,
                x.NewValuesJson
            });
            var reasonPresentation = reasonContext is null ? null : new AuditReasonPresentation(
                reasonContext.Origin,
                ReasonActor(reasonContext.InitiatorKind, reasonContext.InitiatorUserId),
                ReasonActor(reasonContext.AuthorKind, reasonContext.AuthorUserId),
                reasonContext.OriginTaskId);
            var auditDetail = includeDetails ? JsonSerializer.Serialize(new
            {
                row = new
                {
                    id = $"{x.Timestamp:O}:{x.CorrelationId}:{x.Action}",
                    x.Timestamp,
                    username = string.IsNullOrWhiteSpace(x.Username) ? actor?.Username ?? "Sistema" : x.Username,
                    x.Action,
                    x.TargetEntityType,
                    x.TargetEntityPublicId,
                    x.Result,
                    x.CorrelationId,
                    x.IpAddress,
                    x.EventCode,
                    x.ErrorCode,
                    x.Source,
                    x.Module,
                    x.Category,
                    x.Severity,
                    x.EventType,
                    x.Message,
                    x.RequestPath,
                    x.HttpMethod,
                    x.Justification,
                    reasonPresentation,
                    x.OldValuesJson,
                    x.NewValuesJson,
                    changeSummary = changeDetails.CompactSummary,
                    changeCount = changeDetails.FieldCount,
                    isDataChange = AuditActionCatalog.IsDataChange(x),
                    isPersonCreationReservation = x.TargetEntityType == nameof(Person)
                        && x.Action == ExecutionOperationTypes.Create,
                },
                changePresentation = changeDetails.Presentation,
            }, ReportRowMetadataJsonOptions) : string.Empty;

            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"{x.Id:D20}",
                ["__audit_detail"] = auditDetail,
                ["fecha"] = FormatDate(x.Timestamp),
                ["usuario"] = ReportUserPresentation.Format(string.IsNullOrWhiteSpace(x.Username) ? actor?.Username : x.Username, actor?.PersonName, "Sistema"),
                ["solicitado_por"] = reasonContext is null ? "—" : ReasonActor(reasonContext.InitiatorKind, reasonContext.InitiatorUserId),
                ["autor_motivo"] = reasonContext is null ? "—" : ReasonActor(reasonContext.AuthorKind, reasonContext.AuthorUserId),
                ["tarea_origen"] = reasonContext?.OriginTaskId?.ToString() ?? "—",
                ["categoria"] = string.IsNullOrWhiteSpace(x.Category) ? "Auditoría" : x.Category,
                ["modulo"] = string.IsNullOrWhiteSpace(x.Module) ? "—" : x.Module,
                ["accion"] = TranslateAuditAction(x.Action),
                ["entidad"] = string.IsNullOrWhiteSpace(x.TargetEntityType) ? "—" : x.TargetEntityType,
                ["registro"] = recordLabel,
                ["campos_modificados"] = changeDetails.FieldsText,
                ["antes"] = changeDetails.BeforeText,
                ["despues"] = changeDetails.AfterText,
                ["cambio"] = changeDetails.CompactSummary,
                ["motivo"] = string.IsNullOrWhiteSpace(x.Justification) ? "—" : x.Justification,
                ["resultado"] = TranslateResult(x.Result),
                ["severidad"] = string.IsNullOrWhiteSpace(x.Severity) ? "—" : x.Severity,
                ["ip"] = string.IsNullOrWhiteSpace(x.IpAddress) ? "—" : x.IpAddress,
                ["ruta"] = string.IsNullOrWhiteSpace(x.RequestPath) ? "—" : x.RequestPath,
                ["metodo"] = string.IsNullOrWhiteSpace(x.HttpMethod) ? "—" : x.HttpMethod,
                ["codigo"] = string.IsNullOrWhiteSpace(x.EventCode) ? "—" : x.EventCode,
                ["error_code"] = errorCode,
                ["mensaje"] = message,
                ["detalle_error"] = errorDetail,
                ["justificacion"] = string.IsNullOrWhiteSpace(x.Justification) ? "—" : x.Justification,
                ["fuente"] = string.IsNullOrWhiteSpace(x.Source) ? "—" : x.Source,
                ["tipo_evento"] = string.IsNullOrWhiteSpace(x.EventType) ? "—" : x.EventType,
                ["detalle_tecnico"] = SanitizeReportTechnicalDetails(technical),
                ["correlacion_tecnica"] = string.IsNullOrWhiteSpace(x.CorrelationId) ? "—" : x.CorrelationId
            };
        }).ToList();
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, code), filters, limit, code.Equals("AUD_LOGIN", StringComparison.OrdinalIgnoreCase) ? "AUD_LOGIN" : "AUD_ACTIVITY");
    }

    private async Task<List<Dictionary<string, string>>> BuildLoadEventRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        ReportLoadWindow? window = null
    )
    {
        var rows = new List<Dictionary<string, string>>();
        var batchQuery = ApplyCreatedRange(_db.MatrixImportBatches.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo);
        if (window is not null) batchQuery = batchQuery.Where(x => window.BatchIds.Contains(x.Id));
        var batches = await batchQuery.OrderByDescending(x => x.CreatedAt).Select(x => new
        {
            x.Id, x.PublicId, x.MatrixGroupId, x.CreatedBySysUserId, x.CommittedAt, x.CreatedAt,
            x.FileName, x.Status, x.TotalRows, x.ValidRows, x.ErrorRows, x.WarningRows, x.Summary, x.ImportNumber
        }).ToListAsync(cancellationToken);
        var matrixGroupIds = batches.Select(x => x.MatrixGroupId).Distinct().ToArray();
        var matrixGroupCodes = await _db.MatrixGroups.AsNoTracking().IgnoreQueryFilters()
            .Where(x => matrixGroupIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Code, cancellationToken);
        var batchAuditUsers = (await ReportUserPresentation.ReadAsync(_db, batches.Select(x => x.CreatedBySysUserId), ct: cancellationToken))
            .ToDictionary(x => x.InternalId);
        rows.AddRange(batches.Select(x => new Dictionary<string, string>
        {
            ["__sort_id"] = $"matrix:{x.Id:D20}",
            ["fecha"] = FormatDate(x.CommittedAt ?? x.CreatedAt),
            ["tipo_carga"] = "Matrix",
            ["origen"] = matrixGroupCodes.TryGetValue(x.MatrixGroupId, out var matrixGroupCode) ? matrixGroupCode : "Matriz",
            ["conector"] = "—",
            ["accion"] = "Importación de matriz",
            ["archivo"] = string.IsNullOrWhiteSpace(x.FileName) ? "—" : x.FileName,
            ["estado"] = x.Status,
            ["resultado"] = ImportResultLabel(x.Status),
            ["filas_totales"] = x.TotalRows.ToString(),
            ["filas_validas"] = x.ValidRows.ToString(),
            ["filas_error"] = x.ErrorRows.ToString(),
            ["advertencias"] = x.WarningRows.ToString(),
            ["usuario"] = x.CreatedBySysUserId.HasValue && batchAuditUsers.TryGetValue(x.CreatedBySysUserId.Value, out var actor)
                ? ReportUserPresentation.Format(actor.Username, actor.PersonName) : "Sistema",
            ["mensaje"] = string.IsNullOrWhiteSpace(x.Summary) ? $"{x.ValidRows}/{x.TotalRows} filas válidas" : x.Summary,
            ["codigo"] = string.IsNullOrWhiteSpace(x.ImportNumber) ? $"MATRIX-{x.Id:0000}" : x.ImportNumber,
            ["correlacion_tecnica"] = x.PublicId.ToString()
        }));

        var runQuery = _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (window is not null) runQuery = runQuery.Where(x => window.RunIds.Contains(x.Id));
        if (dateFrom.HasValue)
        {
            runQuery = runQuery.Where(x => x.StartedAt >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            runQuery = runQuery.Where(x => x.StartedAt <= dateTo.Value);
        }
        var connectorRuns = await runQuery.OrderByDescending(x => x.StartedAt).Select(x => new
        {
            x.Id, x.PublicId, x.StartedAt, x.ConnectorId, x.TriggeredBy, x.Status,
            x.RecordsRead, x.RecordsNormalized, x.ErrorCount, x.WarningCount, x.Summary, x.RunNumber
        }).ToListAsync(cancellationToken);
        var connectorActors = (await ReportUserPresentation.ReadAsync(_db, usernames: connectorRuns.Select(x => x.TriggeredBy), ct: cancellationToken))
            .ToDictionary(x => x.Username, StringComparer.OrdinalIgnoreCase);
        var connectorIds = connectorRuns.Select(x => x.ConnectorId).ToHashSet();
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters().Where(x => connectorIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, TechnicalConnectionType = x.TechnicalConnection.Type })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        rows.AddRange(connectorRuns.Select(x =>
        {
            connectors.TryGetValue(x.ConnectorId, out var connector);
            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"connector:{x.Id:D20}",
                ["fecha"] = FormatDate(x.StartedAt),
                ["tipo_carga"] = "Connector",
                ["origen"] = connector?.TechnicalConnectionType ?? "Conector",
                ["conector"] = connector?.Name ?? x.ConnectorId.ToString(),
                ["accion"] = "Lectura de conector",
                ["archivo"] = "—",
                ["estado"] = x.Status,
                ["resultado"] = ImportResultLabel(x.Status),
                ["filas_totales"] = x.RecordsRead.ToString(),
                ["filas_validas"] = x.RecordsNormalized.ToString(),
                ["filas_error"] = x.ErrorCount.ToString(),
                ["advertencias"] = x.WarningCount.ToString(),
                ["usuario"] = ReportUserPresentation.Format(x.TriggeredBy, connectorActors.GetValueOrDefault(x.TriggeredBy)?.PersonName, "Sistema"),
                ["mensaje"] = string.IsNullOrWhiteSpace(x.Summary) ? $"{x.RecordsNormalized}/{x.RecordsRead} registros normalizados" : x.Summary,
                ["codigo"] = string.IsNullOrWhiteSpace(x.RunNumber) ? $"CONN-{x.Id:0000}" : x.RunNumber,
                ["correlacion_tecnica"] = x.PublicId.ToString()
            };
        }));

        var auditQuery = _db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (window is not null) auditQuery = auditQuery.Where(x => window.AuditIds.Contains(x.Id));
        if (dateFrom.HasValue)
        {
            auditQuery = auditQuery.Where(x => x.Timestamp >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            auditQuery = auditQuery.Where(x => x.Timestamp <= dateTo.Value);
        }
        var auditRows = await auditQuery.OrderByDescending(x => x.Timestamp).Select(x => new
        {
            x.Id, x.Timestamp, x.Username, x.SysUserPublicId, x.Action, x.Message, x.Module,
            x.Category, x.Result, x.EventCode, x.CorrelationId, x.Justification
        }).ToListAsync(cancellationToken);
        var loadAuditActors = await ReportUserPresentation.ReadAsync(_db,
            publicIds: auditRows.Where(x => x.SysUserPublicId.HasValue).Select(x => x.SysUserPublicId!.Value),
            usernames: auditRows.Where(x => !x.SysUserPublicId.HasValue).Select(x => x.Username), ct: cancellationToken);
        var loadActorsById = loadAuditActors.ToDictionary(x => x.Id);
        var loadActorsByUsername = loadAuditActors.ToDictionary(x => x.Username, StringComparer.OrdinalIgnoreCase);
        rows.AddRange(auditRows.Where(x => ContainsAny(x.Action + " " + x.Message + " " + x.Module + " " + x.Category, "seed", "import", "carga", "connector", "matriz", "matrix")).Select(x => new Dictionary<string, string>
        {
            ["__sort_id"] = $"audit:{x.Id:D20}",
            ["fecha"] = FormatDate(x.Timestamp),
            ["tipo_carga"] = ContainsAny(x.Action + x.Message, "seed", "import", "carga") ? "Carga" : ContainsAny(x.Action + x.Message, "connector") ? "Conector" : "Matriz",
            ["origen"] = string.IsNullOrWhiteSpace(x.Module) ? "Auditoría" : x.Module,
            ["conector"] = "—",
            ["accion"] = TranslateAuditAction(x.Action),
            ["archivo"] = "—",
            ["estado"] = x.Result,
            ["resultado"] = TranslateResult(x.Result),
            ["filas_totales"] = "—",
            ["filas_validas"] = "—",
            ["filas_error"] = x.Result.Equals("Failed", StringComparison.OrdinalIgnoreCase) ? "1" : "0",
            ["advertencias"] = "0",
            ["usuario"] = ReportUserPresentation.Format(x.Username,
                (x.SysUserPublicId.HasValue ? loadActorsById.GetValueOrDefault(x.SysUserPublicId.Value)
                    : loadActorsByUsername.GetValueOrDefault(x.Username))?.PersonName, "Sistema"),
            ["mensaje"] = string.IsNullOrWhiteSpace(x.Message) ? x.Justification : x.Message,
            ["codigo"] = string.IsNullOrWhiteSpace(x.EventCode) ? x.Action : x.EventCode,
            ["correlacion_tecnica"] = string.IsNullOrWhiteSpace(x.CorrelationId) ? "Sin correlación" : x.CorrelationId
        }));

        return ReportRowOrdering.Apply(ApplyReportFilters(ReportRowOrdering.Apply(rows, new Dictionary<string, string> { ["sortBy"] = "fecha", ["sortDir"] = "desc" }, int.MaxValue, "LOAD_EVENTS"), filters, "LOAD_EVENTS"), filters, limit, "LOAD_EVENTS");
    }

    private async Task<List<Dictionary<string, string>>> BuildOrgStructureRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var companies = await ApplyCreatedRange(_db.Companies.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && !x.CreationPending), dateFrom, dateTo).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var units = await ApplyCreatedRange(_db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var companyIds = units.Select(x => x.CompanyId).Where(x => x.HasValue).Select(x => x!.Value).Concat(companies.Select(x => x.Id)).ToHashSet();
        var orgUnitIds = units.Select(x => (long?)x.Id).Concat(units.Select(x => x.ParentOrganizationUnitId)).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var unitTypeIds = units.Select(x => x.OrganizationUnitTypeId).ToHashSet();
        var responsibleIds = units.Select(x => x.ResponsiblePersonId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var companyMap = await _db.Companies.AsNoTracking().IgnoreQueryFilters().Where(x => companyIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var unitMap = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters().Where(x => orgUnitIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var unitTypeMap = await _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters().Where(x => unitTypeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var personMap = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => responsibleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var rows = new List<Dictionary<string, string>>();
        rows.AddRange(companies.Select(x => new Dictionary<string, string>
        {
            ["__sort_id"] = $"company:{x.Id:D20}",
            ["tipo"] = "Empresa",
            ["codigo"] = x.Code,
            ["nombre"] = x.Name,
            ["empresa"] = x.Name,
            ["padre"] = "—",
            ["estado"] = "Activo",
            ["responsable"] = "—",
            ["creado"] = FormatDate(x.CreatedAt),
                ["modificado"] = FormatDate(x.UpdatedAt),
                ["descripcion"] = x.Description
        }));
        rows.AddRange(units.Select(x =>
        {
            var parent = x.ParentOrganizationUnitId.HasValue && unitMap.TryGetValue(x.ParentOrganizationUnitId.Value, out var parentValue) ? parentValue : null;
            var company = x.CompanyId.HasValue && companyMap.TryGetValue(x.CompanyId.Value, out var companyValue) ? companyValue : null;
            var responsible = x.ResponsiblePersonId.HasValue && personMap.TryGetValue(x.ResponsiblePersonId.Value, out var personValue) ? personValue : null;
            unitTypeMap.TryGetValue(x.OrganizationUnitTypeId, out var unitType);
            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"unit:{x.Id:D20}",
                ["__organization_unit_type_id"] = unitType?.PublicId.ToString() ?? string.Empty,
                ["tipo"] = unitType?.Name ?? "Unidad organizativa",
                ["codigo"] = x.Code,
                ["nombre"] = x.Name,
                ["empresa"] = company?.Name ?? "—",
                ["padre"] = parent?.Name ?? company?.Name ?? "—",
                ["estado"] = StatusLabel(x.Status),
                ["responsable"] = PersonName(responsible),
                ["creado"] = FormatDate(x.CreatedAt),
                ["modificado"] = FormatDate(x.UpdatedAt),
                ["descripcion"] = x.Description
            };
        }));
        rows = ApplyEntityIdFilters(rows, filters,
            ("organization_unit_type_public_id", "__organization_unit_type_id"));
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "ORG_STRUCTURE"), filters, limit, "ORG_STRUCTURE");
    }

    private async Task<List<Dictionary<string, string>>> BuildPersonListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var personCrud = _personCrud
            ?? throw new InvalidOperationException("La consulta canónica de Identidades no está disponible para el reporte.");
        var personBoundary = _personBoundary
            ?? throw new InvalidOperationException("La proyección pública de Identidades no está disponible para el reporte.");

        const int batchSize = 1000;
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var listFilters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["isDeleted"] = "false"
        };

        var employmentStatus = OptionalReportFilter(filters, "employmentStatus")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(employmentStatus)
            && !employmentStatus.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            listFilters["employmentStatus"] = employmentStatus;
        }

        var primaryPositionId = OptionalReportFilter(filters, PersonPrimaryPositionQueries.FilterName) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(primaryPositionId))
        {
            listFilters[PersonPrimaryPositionQueries.FilterName] = primaryPositionId;
        }
        foreach (var filter in filters.Where(x => PersonOrganizationScopeQueries.IsScopeFilter(x.Key)))
            listFilters[filter.Key] = filter.Value;

        var search = OptionalReportFilter(filters, "search");
        var sortBy = PersonListSortField(OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        while (rows.Count < requestedLimit)
        {
            var result = await personCrud.ListAsync(
                new PagedRequest(page, batchSize, search, sortBy, sortDir, listFilters),
                cancellationToken);
            if (result.Items.Count == 0)
            {
                break;
            }

            var people = await personBoundary.ToResponsesAsync(result.Items, cancellationToken);
            foreach (var person in people)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = person.Id.ToString(),
                    ["nombre"] = person.FullName,
                    ["notas"] = person.Notes,
                    ["posicion_principal"] = person.PrimaryPosition?.Name ?? "Sin posición principal",
                    ["legajo"] = person.EmployeeNumber,
                    ["email"] = person.Email,
                    ["tareas_pendientes"] = string.Join("\u001F", person.PendingOperations
                        .Select(GovernedOperationPresentation.Label)
                        .Where(label => !string.IsNullOrWhiteSpace(label))
                        .Distinct(StringComparer.OrdinalIgnoreCase)),
                    ["estado"] = StatusLabel(person.EmploymentStatus)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * batchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private async Task<List<Dictionary<string, string>>> BuildApplicationListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var management = _businessApplicationManagement
            ?? throw new InvalidOperationException("La consulta canónica de Aplicaciones no está disponible para el reporte.");

        const int batchSize = 1000;
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var listFilters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var status = OptionalReportFilter(filters, "status")
            ?? OptionalReportFilter(filters, "statusFilter")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(status)
            && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            listFilters["status"] = status.Equals("active", StringComparison.OrdinalIgnoreCase)
                ? "Active"
                : status.Equals("inactive", StringComparison.OrdinalIgnoreCase)
                    ? "Inactive"
                    : status;
        }

        var businessProcessId = OptionalReportFilter(filters, "businessProcessId")
            ?? OptionalReportFilter(filters, "proceso_negocio")
            ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(businessProcessId))
        {
            listFilters["businessProcessId"] = businessProcessId;
        }

        var search = OptionalReportFilter(filters, "search");
        var sortBy = ApplicationListSortField(OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        var allProcesses = await _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.PublicId, x.Name })
            .ToDictionaryAsync(x => x.PublicId, x => x.Name, cancellationToken);

        while (rows.Count < requestedLimit)
        {
            var result = await management.ListAsync(
                new PagedRequest(page, batchSize, search, sortBy, sortDir, listFilters),
                cancellationToken);

            if (result.Items.Count == 0)
            {
                break;
            }

            var identities = result.Items.ToDictionary(x => x.Id, x => x.PublicId);
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(
                _db,
                nameof(BusinessApplication),
                identities,
                cancellationToken);

            foreach (var app in result.Items)
            {
                var processNames = app.BusinessProcessPublicIds
                    .Select(id => allProcesses.GetValueOrDefault(id))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .ToArray();

                var appSummaries = summaries.GetValueOrDefault(app.Id);
                var pendingLabels = appSummaries is not null
                    ? string.Join("\u001F", appSummaries
                        .Select(GovernedOperationPresentation.Label)
                        .Where(label => !string.IsNullOrWhiteSpace(label))
                        .Distinct(StringComparer.OrdinalIgnoreCase))
                    : string.Empty;

                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = app.Id.ToString(),
                    ["nombre"] = app.Name,
                    ["codigo"] = app.Code,
                    ["procesos_negocio"] = string.Join(" · ", processNames),
                    ["criticidad"] = SeverityLabel(app.Criticality),
                    ["tareas_pendientes"] = pendingLabels,
                    ["estado"] = StatusLabel(app.Status)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * batchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private static string ApplicationListSortField(string sortBy)
    {
        return sortBy.Trim().ToLowerInvariant() switch
        {
            "" or "name" or "nombre" => "name",
            "code" or "codigo" => "code",
            "status" or "estado" => "status",
            "criticality" or "criticidad" => "criticality",
            "governance" or "tareas_pendientes" => "governance",
            _ => sortBy
        };
    }

    private static string PersonListSortField(string sortBy)
    {
        return sortBy.Trim().ToLowerInvariant() switch
        {
            "" or "nombre" => "visibleName",
            "posicion_principal" => PersonPrimaryPositionQueries.SortName,
            "legajo" => "employeeNumber",
            "estado" => "employmentStatus",
            "visiblename" => "visibleName",
            "primaryposition" => PersonPrimaryPositionQueries.SortName,
            "employeenumber" => "employeeNumber",
            "employmentstatus" => "employmentStatus",
            "email" => "email",
            _ => throw new ArgumentException("La columna seleccionada no admite ordenamiento en el listado de Identidades.")
        };
    }

    private async Task<List<Dictionary<string, string>>> BuildPersonnelRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedPersonIds = null,
        DateTimeOffset? effectiveAt = null
    )
    {
        // Este reporte es una foto del estado organizativo actual. La antigüedad de
        // contratación no debe ocultar personas cuando el usuario no pide un reporte
        // histórico. Los filtros Desde/Hasta se omiten deliberadamente.
        var selectedPersonId = TryGuidFilter(filters, "person_public_id");
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (!selectedPersonId.HasValue || x.PublicId == selectedPersonId.Value)
                && (selectedPersonIds == null || selectedPersonIds.Contains(x.Id)))
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ToListAsync(cancellationToken);
        var personIds = persons.Select(x => x.Id).ToHashSet();
        var now = effectiveAt ?? DateTimeOffset.UtcNow;

        var organizationalAssignments = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, now)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            where !pair.IsDeleted && personIds.Contains(assignment.PersonId)
            select new { assignment.Id, assignment.PersonId, assignment.IsPrimary, assignment.ValidFrom, pair.PositionId, pair.OrganizationUnitId })
            .ToListAsync(cancellationToken);
        var laborAssignments = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && personIds.Contains(x.PersonId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom.Value <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo.Value >= now))
            .ToListAsync(cancellationToken);

        var companyIds = persons.Select(x => x.CompanyId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var positionIds = organizationalAssignments.Select(x => x.PositionId).ToHashSet();
        var laborRoleIds = laborAssignments.Select(x => x.LaborRoleId).ToHashSet();
        var costCenterIds = persons.Select(x => x.CostCenterId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();

        var companies = await _db.Companies.AsNoTracking().IgnoreQueryFilters().Where(x => companyIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var organizationUnitIds = organizationalAssignments.Select(x => x.OrganizationUnitId).ToHashSet();
        var organizationUnits = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters().Where(x => organizationUnitIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var organizationUnitTypeIds = organizationUnits.Values.Select(x => x.OrganizationUnitTypeId).ToHashSet();
        var organizationUnitTypes = await _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters().Where(x => organizationUnitTypeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var positions = await _db.Positions.AsNoTracking().IgnoreQueryFilters().Include(x => x.ResponsiblePerson).Where(x => positionIds.Contains(x.Id) && !x.IsDeleted).ToDictionaryAsync(x => x.Id, cancellationToken);
        var primaryPositions = await PersonPrimaryPositionQueries.LoadByPersonAsync(_db, personIds, now, cancellationToken);
        var laborRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective().Where(x => laborRoleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var costCenters = await _db.CostCenters.AsNoTracking().IgnoreQueryFilters().Where(x => costCenterIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var accountCounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId.HasValue && personIds.Contains(x.PersonId.Value))
            .GroupBy(x => x.PersonId!.Value)
            .Select(group => new { PersonId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(x => x.PersonId, x => x.Count, cancellationToken);

        var positionsByPerson = organizationalAssignments.GroupBy(x => x.PersonId).ToDictionary(
            group => group.Key,
            group => group.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.ValidFrom).ToList());
        var rolesByPerson = laborAssignments.GroupBy(x => x.PersonId).ToDictionary(
            group => group.Key,
            group => group.OrderBy(x => x.ValidFrom).ToList());

        var rows = persons.Select(person =>
        {
            var assignedPositionIds = positionsByPerson.TryGetValue(person.Id, out var assignedPositions)
                ? assignedPositions.Select(x => x.PositionId)
                : Enumerable.Empty<long>();
            var allPositionIds = assignedPositionIds.Distinct().ToList();
            var positionNames = JoinNames(allPositionIds.Select(id => positions.TryGetValue(id, out var position) ? position.Name : null));
            var primaryAssignment = primaryPositions.TryGetValue(person.Id, out var principal)
                ? assignedPositions?.FirstOrDefault(x => x.Id == principal.AssignmentId)
                : null;
            var primaryPositionId = primaryAssignment?.PositionId;
            var primaryPositionValue = primaryPositionId.HasValue ? positions.GetValueOrDefault(primaryPositionId.Value) : null;
            var primaryPosition = primaryPositionValue?.Name ?? "—";
            var unit = primaryAssignment is not null && organizationUnits.TryGetValue(primaryAssignment.OrganizationUnitId, out var unitValue) ? unitValue : null;
            var unitType = unit is not null && organizationUnitTypes.TryGetValue(unit.OrganizationUnitTypeId, out var typeValue) ? typeValue : null;

            var roleNames = rolesByPerson.TryGetValue(person.Id, out var assignedRoles)
                ? JoinNames(assignedRoles.Select(x => laborRoles.TryGetValue(x.LaborRoleId, out var role) ? role.Name : null))
                : "—";
            var laborRolePublicIds = assignedRoles?.Where(x => laborRoles.ContainsKey(x.LaborRoleId))
                .Select(x => laborRoles[x.LaborRoleId].PublicId).ToArray() ?? Array.Empty<Guid>();
            var branchName = unit is not null && (ContainsAny(unitType?.Name, "Branch", "Sucursal") || ContainsAny(unit.Name, "Sucursal"))
                ? unit.Name
                : "—";
            var relationshipSummary = $"Posiciones: {positionNames}; roles laborales: {roleNames}";

            return new Dictionary<string, string>
            {
                ["__sort_id"] = $"{person.Id:D20}",
                ["__default_last_name"] = person.LastName,
                ["__default_first_name"] = person.FirstName,
                ["__person_id"] = person.PublicId.ToString(),
                ["__organization_unit_id"] = unit?.PublicId.ToString() ?? string.Empty,
                ["__organization_unit_type_id"] = unitType?.PublicId.ToString() ?? string.Empty,
                ["__cost_center_id"] = person.CostCenterId.HasValue && costCenters.TryGetValue(person.CostCenterId.Value, out var selectedCostCenter)
                    ? selectedCostCenter.PublicId.ToString() : string.Empty,
                ["__position_ids"] = string.Join(",", allPositionIds.Where(positions.ContainsKey).Select(id => positions[id].PublicId)),
                ["__labor_role_ids"] = string.Join(",", laborRolePublicIds),
                ["legajo"] = person.EmployeeNumber,
                ["persona"] = PersonName(person),
                ["email"] = person.Email,
                ["empresa"] = person.CompanyId.HasValue && companies.TryGetValue(person.CompanyId.Value, out var company) ? company.Name : "—",
                ["unidad_organizativa"] = unit?.Name ?? "—",
                ["sucursal"] = branchName,
                ["tipo_unidad_organizativa"] = unitType?.Name ?? "—",
                ["centro_costo"] = person.CostCenterId.HasValue && costCenters.TryGetValue(person.CostCenterId.Value, out var costCenter) ? costCenter.Name : "—",
                ["posicion_principal"] = primaryPosition,
                ["responsable_posicion_principal"] = primaryPositionValue?.ResponsiblePerson?.FullName ?? "—",
                ["responsables_posiciones_laborales"] = JoinNames(allPositionIds.Where(positions.ContainsKey).Select(id =>
                    $"{positions[id].Name}: {positions[id].ResponsiblePerson?.FullName ?? "Sin asignar"}")),
                ["puesto_laboral"] = primaryPosition,
                ["posiciones_laborales"] = positionNames,
                ["rol_laboral"] = roleNames,
                ["roles_laborales"] = roleNames,
                ["puesto_rol_laboral"] = relationshipSummary,
                ["cuentas"] = accountCounts.TryGetValue(person.Id, out var accounts) ? accounts.ToString() : "0",
                ["relaciones_completas"] = primaryPosition != "—" && roleNames != "—" ? "Sí" : "No",
                ["estado_laboral"] = StatusLabel(person.EmploymentStatus),
                ["estado"] = StatusLabel(person.EmploymentStatus),
                ["alta"] = person.HireDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—",
                ["baja"] = person.TerminationDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"
            };
        }).ToList();
        rows = ApplyEntityIdFilters(rows, filters,
            ("person_public_id", "__person_id"),
            ("organization_unit_public_id", "__organization_unit_id"),
            ("organization_unit_type_public_id", "__organization_unit_type_id"),
            ("cost_center_public_id", "__cost_center_id"),
            ("position_public_id", "__position_ids"),
            ("labor_role_public_id", "__labor_role_ids"));
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "ORG_PERSONNEL_BY_POSITION"), filters, limit, "ORG_PERSONNEL_BY_POSITION");
    }

    private async Task<List<Dictionary<string, string>>> BuildExpectedAccessRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var rows = new List<Dictionary<string, string>>();
        var laborRoleRoles = await ApplyCreatedRange(_db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo).ToListAsync(cancellationToken);
        var laborRolePermissions = await ApplyCreatedRange(_db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted), dateFrom, dateTo).ToListAsync(cancellationToken);

        var laborRoleIds = laborRoleRoles.Select(x => x.LaborRoleId).Concat(laborRolePermissions.Select(x => x.LaborRoleId)).ToHashSet();
        var roleIds = laborRoleRoles.Select(x => x.TechnicalRoleId).ToHashSet();
        var permissionIds = laborRolePermissions.Select(x => x.TechnicalPermissionId).ToHashSet();
        var technicalPlatformIds = new HashSet<long>();
        var appIds = new HashSet<long>();
        var laborRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(x => laborRoleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var connectorIds = roles.Values.Select(x => (long?)x.ConnectorId)
            .Concat(permissions.Values.Select(x => (long?)x.ConnectorId))
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToHashSet();
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var connectorPlatformIds = connectors.ToDictionary(pair => pair.Key, pair => pair.Value.TechnicalConnection.TechnicalPlatformId);
        foreach (var role in roles.Values)
        {
            if (role.ConnectorId is long connectorId && connectorPlatformIds.TryGetValue(connectorId, out var technicalPlatformId))
            {
                technicalPlatformIds.Add(technicalPlatformId);
            }
            if (role.BusinessApplicationId.HasValue) appIds.Add(role.BusinessApplicationId.Value);
        }
        foreach (var permission in permissions.Values)
        {
            if (connectorPlatformIds.GetValueOrDefault(permission.ConnectorId) is { } technicalPlatformId)
            {
                technicalPlatformIds.Add(technicalPlatformId);
            }
            appIds.Add(permission.BusinessApplicationId);
        }
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var apps = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => appIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissionOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active" && permissionIds.Contains(x.TechnicalPermissionId))
            .ToListAsync(cancellationToken);
        var operationsByPermission = permissionOperations
            .GroupBy(x => x.TechnicalPermissionId)
            .ToDictionary(group => group.Key, group => group.ToDictionary(x => x.OperationType, StringComparer.OrdinalIgnoreCase));
        var resourceIds = permissions.Values.Select(x => x.TechnicalAccessResourceId).ToHashSet();
        var resources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && resourceIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        foreach (var item in laborRoleRoles)
        {
            laborRoles.TryGetValue(item.LaborRoleId, out var laborRole);
            roles.TryGetValue(item.TechnicalRoleId, out var role);
            rows.Add(RequirementRow("Rol laboral", "—", laborRole?.Name ?? "Rol laboral", role?.Name ?? "Rol", "Rol", role?.ConnectorId is long connectorId && connectorPlatformIds.TryGetValue(connectorId, out var platformId) ? platformId : null, role?.BusinessApplicationId, true, true, false, "Rol laboral", "Active", technicalPlatforms, apps, role, null, null, null, role?.ConnectorId, connectors));
            rows[^1]["__sort_id"] = $"role:{item.Id:D20}";
            rows[^1]["__labor_role_id"] = laborRole?.PublicId.ToString() ?? string.Empty;
            rows[^1]["__platform_id"] = role?.ConnectorId is long roleConnectorId && connectorPlatformIds.TryGetValue(roleConnectorId, out var rolePlatformId)
                && technicalPlatforms.TryGetValue(rolePlatformId, out var rolePlatform) ? rolePlatform.PublicId.ToString() : string.Empty;
        }
        foreach (var item in laborRolePermissions)
        {
            laborRoles.TryGetValue(item.LaborRoleId, out var laborRole);
            permissions.TryGetValue(item.TechnicalPermissionId, out var permission);
            operationsByPermission.TryGetValue(item.TechnicalPermissionId, out var operations);
            TechnicalAccessResource? resource = null;
            if (permission is not null)
            {
                resources.TryGetValue(permission.TechnicalAccessResourceId, out resource);
            }
            rows.Add(RequirementRow("Rol laboral", "—", laborRole?.Name ?? "Rol laboral", permission?.Name ?? "Permiso", "Permiso", permission is null ? null : connectorPlatformIds.GetValueOrDefault(permission.ConnectorId), permission?.BusinessApplicationId, true, true, false, "Rol laboral", "Active", technicalPlatforms, apps, null, permission, operations, resource, permission?.ConnectorId, connectors));
            rows[^1]["__sort_id"] = $"permission:{item.Id:D20}";
            rows[^1]["__labor_role_id"] = laborRole?.PublicId.ToString() ?? string.Empty;
            rows[^1]["__platform_id"] = permission is not null
                && connectorPlatformIds.TryGetValue(permission.ConnectorId, out var permissionPlatformId)
                && technicalPlatforms.TryGetValue(permissionPlatformId, out var permissionPlatform) ? permissionPlatform.PublicId.ToString() : string.Empty;
        }
        rows = ApplyEntityIdFilters(rows, filters,
            ("labor_role_public_id", "__labor_role_id"),
            ("technical_platform_public_id", "__platform_id"));
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "EXPECTED_MODEL"), filters, limit, "EXPECTED_MODEL");
    }

    private static Dictionary<string, string> RequirementRow(
        string alcance,
        string puesto,
        string rolLaboral,
        string acceso,
        string tipoAcceso,
        long? technicalPlatformId,
        long? appId,
        bool isRequired,
        bool allowed,
        bool isForbidden,
        string source,
        string status,
        IReadOnlyDictionary<long, TechnicalPlatform> technicalPlatforms,
        IReadOnlyDictionary<long, BusinessApplication> apps,
        TechnicalRole? role,
        TechnicalPermission? permission,
        IReadOnlyDictionary<string, TechnicalPermissionOperation>? operations,
        TechnicalAccessResource? resource,
        long? connectorId,
        IReadOnlyDictionary<long, Connector> connectors
    )
    {
        var technicalPlatform = technicalPlatformId.HasValue && technicalPlatforms.TryGetValue(technicalPlatformId.Value, out var technicalPlatformValue) ? technicalPlatformValue.Name : "—";
        var app = appId.HasValue && apps.TryGetValue(appId.Value, out var appValue) ? appValue.Name : "—";
        var connector = connectorId.HasValue && connectors.TryGetValue(connectorId.Value, out var connectorValue) ? connectorValue : null;
        var objectReference = FirstText(resource?.ExternalReference, resource?.ResourcePath, permission?.Code, "—");
        var assignmentMechanism = PermissionAssignmentMechanism(permission, resource, connector);
        var operationMode = PermissionOperationMode(operations);
        return new Dictionary<string, string>
        {
            ["alcance"] = alcance,
            ["puesto"] = puesto != "—" ? puesto : rolLaboral,
            ["puesto_laboral"] = puesto,
            ["rol_laboral"] = rolLaboral,
            ["plataforma_tecnica"] = technicalPlatform,
            ["aplicacion"] = app,
            ["tipo"] = tipoAcceso,
            ["tipo_acceso"] = tipoAcceso,
            ["acceso_esperado"] = acceso,
            ["rol_permiso"] = acceso,
            ["mecanismo_asignacion"] = assignmentMechanism,
            ["objeto_tecnico"] = objectReference,
            ["conector"] = connector?.Name ?? "Sin conector configurado",
            ["tipo_conector"] = connector?.TechnicalConnection.Type ?? "—",
            ["comando_consulta"] = OperationTemplate(operations, TechnicalPermissionOperationTypes.Query),
            ["comando_alta"] = OperationTemplate(operations, TechnicalPermissionOperationTypes.Grant),
            ["comando_baja"] = OperationTemplate(operations, TechnicalPermissionOperationTypes.Revoke),
            ["comando_validacion"] = OperationTemplate(operations, TechnicalPermissionOperationTypes.Verify),
            ["comando_reversion"] = OperationTemplate(operations, TechnicalPermissionOperationTypes.Rollback),

            ["modo_aplicacion"] = operationMode,
            ["requiere_aprobacion"] = permission is null ? "No" : "Según política aplicable",
            ["dry_run"] = "No aplica",
            ["requerido"] = isRequired ? "Sí" : "No",
            ["permitido"] = allowed ? "Sí" : "No",
            ["prohibido"] = isForbidden ? "Sí" : "No",
            ["criticidad"] = SeverityLabel(role?.Criticality ?? permission?.Criticality ?? "Sin clasificar"),
            ["fuente"] = source,
            ["estado"] = StatusLabel(status)
        };
    }

    private static string OperationTemplate(
        IReadOnlyDictionary<string, TechnicalPermissionOperation>? operations,
        string operationType
    )
    {
        return operations is not null && operations.TryGetValue(operationType, out var operation)
            ? FirstText(operation.CommandTemplate, operation.ExecutionMode)
            : "No configurado";
    }

    private static string PermissionOperationMode(
        IReadOnlyDictionary<string, TechnicalPermissionOperation>? operations
    )
    {
        if (operations is null || operations.Count == 0)
        {
            return "Sin operación configurada";
        }
        if (operations.Values.Any(x => x.ExecutionMode == TechnicalPermissionExecutionModes.Automatic || x.ExecutionMode == TechnicalPermissionExecutionModes.InheritConnector))
        {
            return "Automático controlado";
        }
        return "No disponible";
    }

    private static string PermissionAssignmentMechanism(
        TechnicalPermission? permission,
        TechnicalAccessResource? resource,
        Connector? connector
    )
    {
        var material = string.Join(' ', new[]
        {
            permission?.Action,
            resource?.ResourceType,
            resource?.ExternalReferenceType,
            resource?.ExternalReference,
            connector?.TechnicalConnection.Type
        }.Where(value => !string.IsNullOrWhiteSpace(value))).ToLowerInvariant();
        if (ContainsAny(material, "active directory", "activedirectory", "ldap", "adgroup", "directorygroup", "grupo ad"))
        {
            return "Membresía en grupo de Active Directory";
        }
        if (ContainsAny(material, "sql", "grant", "database", "schema", "rolemembership"))
        {
            return "Rol o permiso SQL";
        }
        if (ContainsAny(material, "sap", "pfcg", "bapi", "authorization"))
        {
            return "Rol / perfil SAP";
        }
        if (ContainsAny(material, "permission set", "permissionset", "rest", "api", "oauth"))
        {
            return "Permiso de aplicación mediante API";
        }
        return connector is not null && permission is not null ? "Acción ejecutada por conector" : "Asignación manual documentada";
    }

    private static IReadOnlyDictionary<string, string> BuildReportKpis(
        string code,
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        if (normalized == "APPROVAL_HISTORY") return BuildApprovalReportKpis(rows);
        if (IsOperationalAccessReport(normalized))
        {
            return new Dictionary<string, string>
            {
                ["Filas"] = rows.Count.ToString(),
                ["Identidades"] = rows.Select(x => x.GetValueOrDefault("__person_id", string.Empty))
                    .Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Count().ToString(),
                ["Cuentas"] = rows.Select(x => x.GetValueOrDefault("__account_id", string.Empty))
                    .Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Count().ToString(),
                ["Privilegiadas"] = rows.Count(x => IsPositive(Value(x, "privilegiada"))).ToString(),
                ["Plataformas Técnicas"] = rows.Select(x => Value(x, "plataforma_tecnica"))
                    .Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString()
            };
        }
        if (normalized == "PLATFORM_CHANGE_EVIDENCE")
        {
            return new Dictionary<string, string>
            {
                ["Identidades"] = rows.Select(x => Value(x, "persona"))
                    .Where(x => x != "—" && !x.Contains("no identificada", StringComparison.OrdinalIgnoreCase)
                        && !x.Contains("sin identificar", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Cuentas"] = rows.Select(x => Value(x, "cuenta")).Where(x => x != "—")
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Proveedores técnicos"] = rows.Select(x => Value(x, "plataforma")).Where(x => x != "—")
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Operaciones"] = rows.Count.ToString()
            };
        }
        if (normalized.Contains("REM") || normalized.Contains("RMD"))
        {
            var done = rows.Count(x => ContainsAny(Value(x, "estado"), "Verificada", "Ejecutada", "Cerrada", "Corregido", "Remediado"));
            var exceptions = rows.Count(x => ContainsAny(Value(x, "estado"), "Excepción", "Excepcion") || ContainsAny(Value(x, "resultado"), "Excepción", "Excepcion"));
            var pending = Math.Max(0, rows.Count - done - exceptions);
            return new Dictionary<string, string>
            {
                ["Remediaciones"] = rows.Count.ToString(),
                ["Pendientes"] = pending.ToString(),
                ["Ejecutadas"] = done.ToString(),
                ["Excepciones"] = exceptions.ToString(),
                ["Con evidencia"] = rows.Count(x => Value(x, "evidencia") != "—").ToString(),
                ["Avance"] = rows.Count == 0 ? "0%" : $"{Math.Round((done + exceptions) * 100m / rows.Count, 1)}%"
            };
        }
        if (normalized.Contains("DEV") || normalized.Contains("SOD"))
        {
            return new Dictionary<string, string>
            {
                ["Detecciones"] = rows.Count.ToString(),
                ["Críticos/Altos"] = rows.Count(x => ContainsAny(Value(x, "severidad"), "Crítica", "Critica", "Alta", "Critical", "High")).ToString(),
                ["Abiertos"] = rows.Count(x => ContainsAny(Value(x, "estado"), "Abierto", "Open", "Pendiente", "Review")).ToString(),
                ["Remediados"] = rows.Count(x => ContainsAny(Value(x, "estado"), "Remediado", "Verificada", "Cerrado", "Closed")).ToString(),
                ["Personas"] = rows.Select(x => Value(x, "persona")).Where(x => x != "—" && !x.Contains("no identificada", StringComparison.OrdinalIgnoreCase) && !x.Contains("sin identificar", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString()
            };
        }
        if (normalized.Contains("CERT") || normalized.Contains("CAMPAIGN"))
        {
            var evaluatedItemRows = rows
                .Where(x => !Value(x, "tipo_fila").Equals("Cobertura sin accesos aplicables", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var withoutDeviation = evaluatedItemRows.Count(IsCertificationWithoutDeviationResult);
            var accessDeviations = evaluatedItemRows.Count(IsCertificationDeviationResult);
            var notEvaluable = evaluatedItemRows.Count(IsNotEvaluableCertificationResult);
            var evaluated = withoutDeviation + accessDeviations;
            var percent = evaluated == 0 ? 0 : Math.Round(withoutDeviation * 100m / evaluated, 1);
            return new Dictionary<string, string>
            {
                ["Ítems revisados"] = evaluatedItemRows.Count.ToString(),
                ["Sin desvíos"] = withoutDeviation.ToString(),
                ["Con desvío"] = accessDeviations.ToString(),
                ["No evaluables"] = notEvaluable.ToString(),
                ["% sin desvíos"] = $"{percent}%",
                ["Remediaciones"] = evaluatedItemRows.Count(HasLinkedRemediation).ToString(),
                ["Personas"] = DistinctPrimaryReportValues(rows, "legajo", "persona").Count().ToString()
            };
        }
        if (normalized.Contains("AUD"))
        {
            return new Dictionary<string, string>
            {
                ["Eventos"] = rows.Count.ToString(),
                ["Correctos"] = rows.Count(x => IsPositive(Value(x, "resultado"))).ToString(),
                ["Errores"] = rows.Count(x => IsNegative(Value(x, "resultado"))).ToString(),
                ["Usuarios"] = rows.Select(x => Value(x, "usuario")).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Módulos"] = rows.Select(x => Value(x, "modulo")).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString()
            };
        }
        if (normalized.Contains("LOAD") || normalized.Contains("CARGA"))
        {
            return new Dictionary<string, string>
            {
                ["Eventos de carga"] = rows.Count.ToString(),
                ["Completados"] = rows.Count(x => IsPositive(Value(x, "resultado"))).ToString(),
                ["Con error"] = rows.Count(x => IsNegative(Value(x, "resultado"))).ToString(),
                ["Filas/registros"] = rows.Sum(x => Number(Value(x, "filas_totales"))).ToString(),
                ["Advertencias"] = rows.Sum(x => Number(Value(x, "advertencias"))).ToString()
            };
        }
        if (normalized == "ORG_PERSONNEL_BY_POSITION")
        {
            return new Dictionary<string, string>
            {
                ["Personas"] = rows.Count.ToString(),
                ["Activas"] = rows.Count(x => IsActiveReportValue(Value(x, "estado_laboral"))).ToString(),
                ["Sucursales"] = rows.Select(x => Value(x, "sucursal")).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Posiciones"] = rows.SelectMany(x => Value(x, "__position_ids").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Roles laborales"] = rows.SelectMany(x => Value(x, "__labor_role_ids").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
                ["Relación incompleta"] = rows.Count(x => IsNegative(Value(x, "relaciones_completas"))).ToString()
            };
        }
        if (normalized.Contains("ORG"))
        {
            return new Dictionary<string, string>
            {
                ["Filas"] = rows.Count.ToString(),
                ["Activos"] = rows.Count(x => IsActiveReportValue(Value(x, "estado"))).ToString(),
                ["Empresas"] = rows.Count(x => Value(x, "tipo").Equals("Empresa", StringComparison.OrdinalIgnoreCase)).ToString(),
                ["Unidades organizativas"] = rows.Count(x => !Value(x, "tipo").Equals("Empresa", StringComparison.OrdinalIgnoreCase)).ToString(),
                ["Personas"] = rows.Count(x => Value(x, "legajo") != "—").ToString()
            };
        }
        if (normalized.Contains("EXPECTED"))
        {
            return new Dictionary<string, string>
            {
                ["Reglas esperadas"] = rows.Count.ToString(),
                ["Requeridas"] = rows.Count(x => IsPositive(Value(x, "requerido"))).ToString(),
                ["Permitidas"] = rows.Count(x => IsPositive(Value(x, "permitido"))).ToString(),
                ["Prohibidas"] = rows.Count(x => IsPositive(Value(x, "prohibido"))).ToString(),
                ["Criticidad alta"] = rows.Count(x => ContainsAny(Value(x, "criticidad"), "Alta", "Crítica", "High", "Critical")).ToString()
            };
        }
        return new Dictionary<string, string>
        {
            ["Filas"] = rows.Count.ToString(),
            ["Identidades"] = rows.Select(x => Value(x, "persona")).Where(x => x != "—" && !x.Contains("no identificada", StringComparison.OrdinalIgnoreCase) && !x.Contains("sin identificar", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
            ["Cuentas"] = rows.Select(x => Value(x, "cuenta")).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString(),
            ["Privilegiadas"] = rows.Count(x => IsPositive(Value(x, "privilegiada"))).ToString(),
            ["Plataformas Técnicas"] = rows.Select(x => Value(x, "plataforma_tecnica")).Where(x => x != "—").Distinct(StringComparer.OrdinalIgnoreCase).Count().ToString()
        };
    }

    private string BuildReportContent(
        string code,
        string title,
        string format,
        List<Dictionary<string, string>> rows,
        IReadOnlyList<string> selectedColumns,
        IReadOnlyDictionary<string, string> kpis,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo
    )
    {
        var availableColumns = rows
            .SelectMany(x => x.Keys)
            .Where(x => IsDefaultReportColumn(code, x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var preferred = PreferredColumnsFor(code);
        var isCertificationResult = code.Contains("CERT", StringComparison.OrdinalIgnoreCase)
                                    && !code.Contains("DEV", StringComparison.OrdinalIgnoreCase);
        var maximumDefaultColumns = isCertificationResult ? 32 : 24;
        var visibleDefaultColumns = code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
            ? 8
            : isCertificationResult ? 32 : 16;
        var defaultColumns = availableColumns.Count > 0
            ? preferred.Where(x => availableColumns.Contains(x, StringComparer.OrdinalIgnoreCase)).Concat(availableColumns).Distinct(StringComparer.OrdinalIgnoreCase).Take(maximumDefaultColumns).ToList()
            : preferred.ToList();
        var columns = selectedColumns.Count > 0
            ? selectedColumns.Where(x => IsAvailableReportColumn(code, x)).ToList()
            : defaultColumns.Take(visibleDefaultColumns).ToList();
        if (columns.Count == 0 && (code.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase) || IsOperationalAccessReport(code)))
            columns = defaultColumns.Take(visibleDefaultColumns).ToList();
        if (columns.Count == 0)
        {
            columns = new List<string> { "estado", "detalle" };
        }
        var reportTimeZone = RequiredReportTimeZone();
        var columnSchemas = columns.Select(column => _valuePresenter.Column(code, column)).ToArray();
        var presentationTimer = Stopwatch.StartNew();
        var presentedRows = rows
            .Select(row => _valuePresenter.PresentRow(code, row, columns, reportTimeZone)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase))
            .ToList();
        presentationTimer.Stop();
        LogPresentationPerformance(code, format, presentedRows.Count, columns.Count, presentationTimer.Elapsed);
        if (format == "EXCEL")
        {
            return ReportWorkbookBuilder.BuildBase64(
                code,
                title,
                rows,
                presentedRows,
                columns,
                kpis,
                dateFrom,
                dateTo,
                column => _valuePresenter.Column(code, column).Label,
                (column, value) => _valuePresenter.Present(code, column, value, reportTimeZone),
                reportTimeZone);
        }
        if (format == "CSV")
        {
            return BuildCsv(presentedRows, columns, code);
        }

        return format switch
        {
            "JSON" => JsonSerializer.Serialize(new
            {
                reportCode = code,
                title,
                generatedAt = DateTimeOffset.UtcNow,
                timeZone = RequiredReportTimeZone().Id,
                dateFrom,
                dateTo,
                kpis,
                columns = columnSchemas,
                total = presentedRows.Count,
                rows = presentedRows
            }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
            "TXT" => BuildText(title, presentedRows, columns, kpis, code),
            "PDF" => BuildHtml(code, title, presentedRows, rows, columns, kpis, dateFrom, dateTo, preserveReadableColumns: false),
            _ => BuildHtml(code, title, presentedRows, rows, columns, kpis, dateFrom, dateTo, preserveReadableColumns: true)
        };
    }

    private static List<string> ResolveReportColumns(
        string code,
        IReadOnlyList<Dictionary<string, string>> rows,
        IReadOnlyList<string> selectedColumns
    )
    {
        var availableColumns = rows
            .SelectMany(row => row.Keys)
            .Where(key => IsDefaultReportColumn(code, key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var isCertificationResult = code.Contains("CERT", StringComparison.OrdinalIgnoreCase)
                                    && !code.Contains("DEV", StringComparison.OrdinalIgnoreCase);
        var maximumDefaultColumns = isCertificationResult ? 32 : 24;
        var visibleDefaultColumns = code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
            ? 8
            : isCertificationResult ? 32 : 16;
        var preferred = PreferredColumnsFor(code);
        var defaultColumns = availableColumns.Count > 0
            ? preferred.Where(column => availableColumns.Contains(column, StringComparer.OrdinalIgnoreCase))
                .Concat(availableColumns)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(maximumDefaultColumns)
                .ToList()
            : preferred.ToList();
        var columns = selectedColumns.Count > 0
            ? selectedColumns.Where(column => IsAvailableReportColumn(code, column)).ToList()
            : defaultColumns.Take(visibleDefaultColumns).ToList();
        if (columns.Count == 0 && (code.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase) || IsOperationalAccessReport(code)))
            columns = defaultColumns.Take(visibleDefaultColumns).ToList();
        return columns.Count > 0 ? columns : new List<string> { "estado", "detalle" };
    }

    private static List<string> ResolveAvailableReportColumns(string code, IReadOnlyList<Dictionary<string, string>> rows)
    {
        var preferred = PreferredColumnsFor(code);
        var preferredOrder = preferred.Select((key, index) => (key, index))
            .ToDictionary(item => item.key, item => item.index, StringComparer.OrdinalIgnoreCase);
        return preferred.Concat(rows.SelectMany(row => row.Keys))
            .Where(key => IsDefaultReportColumn(code, key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => preferredOrder.GetValueOrDefault(key, int.MaxValue))
            .ThenBy(key => key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string DisplayReportValue(
        string value
    )
    {
        return (value ?? string.Empty).Replace("\u001F", " · ", StringComparison.Ordinal);
    }

    private string BuildHtml(
        string code,
        string title,
        IReadOnlyList<Dictionary<string, string>> presentedRows,
        IReadOnlyList<Dictionary<string, string>> sourceRows,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> kpis,
        DateTimeOffset? from,
        DateTimeOffset? to,
        bool preserveReadableColumns
    )
    {
        var titleHtml = Html(title);
        var kpiHtml = string.Join("", kpis.Take(6).Select(x => $"<div class='kpi'><strong>{Html(x.Value)}</strong><span>{Html(ReportKpiLabel(x.Key))}</span></div>"));
        var headers = string.Join("", columns.Select(x => $"<th>{Html(HumanReportColumn(code, x))}</th>"));
        var body = presentedRows.Count == 0
            ? $"<tr><td colspan='{Math.Max(1, columns.Count)}' class='empty'>No hay registros para los filtros seleccionados.</td></tr>"
            : string.Join("", presentedRows.Select((row, index) => BuildHtmlReportRow(row, sourceRows[index], columns)));
        var summary = ReportSummaryFor(code);
        var note = ReportNoteFor(code);
        var operationalContext = ReportOperationalContextFor(code, sourceRows);
        var readableColumnCss = preserveReadableColumns
            ? "<style>.tableWrap th,.tableWrap td{min-width:140px;width:140px}</style>"
            : string.Empty;
        var operationalContextHtml = readableColumnCss
            + (string.IsNullOrWhiteSpace(operationalContext) ? string.Empty : $"<div class='summary context'>{Html(operationalContext)}</div>");
        return $"<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><style>body{{font-family:Inter,Segoe UI,Arial,sans-serif;color:#0f172a;margin:0;padding:28px;background:#fff}}h1{{margin:0 0 6px;font-size:24px;font-weight:750;color:#172033}}.meta{{color:#64748b;margin-bottom:16px;font-size:12px}}.summary{{border-left:4px solid #93c5fd;background:#f8fbff;border-radius:12px;padding:12px 14px;margin:14px 0;color:#334155;font-size:13px;line-height:1.5}}.summary.context{{border-left-color:#1d4ed8;background:#f5f9ff;color:#1e293b}}.kpis{{display:grid;grid-template-columns:repeat(6,minmax(0,1fr));gap:10px;margin:14px 0}}.kpi{{border:1px solid #dbe4f0;border-radius:12px;background:#f8fafc;padding:11px}}.kpi strong{{font-size:20px;display:block;color:#1e40af}}.kpi span{{font-size:11px;color:#64748b;font-weight:700}}.tableWrap{{overflow:auto;border:1px solid #dbe4f0;border-radius:14px}}table{{width:100%;border-collapse:collapse;min-width:900px}}th{{background:#f1f5f9;color:#334155;text-align:left;padding:10px;font-size:11px;border-bottom:1px solid #dbe4f0;position:sticky;top:0}}td{{border-bottom:1px solid #e2e8f0;padding:9px;font-size:11px;vertical-align:top;line-height:1.4;max-width:340px;overflow-wrap:anywhere}}tr.errorRow>td{{background:#fff7f7;color:#7f1d1d}}tr.warningRow>td{{background:#fffbeb}}.detailRow td{{background:#f8fafc;padding:0 12px 12px}}details.errorDetails{{border:1px solid #fecaca;border-radius:12px;background:#fff;padding:10px 12px;margin-top:10px}}details.errorDetails summary{{cursor:pointer;font-weight:700;color:#991b1b}}.detailGrid{{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px;margin-top:10px}}.detailFact{{border:1px solid #e2e8f0;border-radius:9px;background:#fff;padding:8px}}.detailFact small{{display:block;color:#64748b;font-weight:700;margin-bottom:3px}}.detailFact strong{{font-size:12px;font-weight:600}}pre{{white-space:pre-wrap;overflow-wrap:anywhere;background:#0f172a;color:#e2e8f0;border-radius:10px;padding:12px;max-height:340px;overflow:auto;font-size:11px}}.empty{{text-align:center;padding:24px;color:#64748b}}.note{{margin-top:16px;color:#64748b;font-size:12px}}@media(max-width:900px){{.kpis{{grid-template-columns:repeat(2,minmax(0,1fr))}}.detailGrid{{grid-template-columns:1fr}}}}@media print{{body{{padding:12px}}details{{display:block}}details>summary{{display:none}}.tableWrap{{overflow:visible}}table{{min-width:0}}}}</style></head><body><h1>{titleHtml}</h1><div class='meta'>Zona horaria: {Html(RequiredReportTimeZone().Id)} · Generado por SATAxis · {Html(SystemTimeZoneConversion.ToSystemTime(DateTimeOffset.UtcNow, RequiredReportTimeZone()).ToString("yyyy-MM-dd HH:mm:ss zzz"))} · Período {Html(FormatDate(from))} a {Html(FormatDate(to))}</div><div class='summary'>{Html(summary)}</div>{operationalContextHtml}<section class='kpis'>{kpiHtml}</section><div class='tableWrap'><table><thead><tr>{headers}</tr></thead><tbody>{body}</tbody></table></div><div class='note'>{Html(note)}</div></body></html>";
    }

    private static string BuildHtmlReportRow(
        Dictionary<string, string> row,
        Dictionary<string, string> sourceRow,
        IReadOnlyList<string> columns
    )
    {
        var isError = IsReportErrorRow(sourceRow);
        var cells = string.Join("", columns.Select(column =>
        {
            var raw = Value(row, column).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            var value = Html(raw);
            if (ReportUserPresentation.IsUserColumn(column) || raw.Contains('\n'))
                value = value.Replace("\n", "<br>", StringComparison.Ordinal);
            return $"<td>{value}</td>";
        }));
        var mainRow = $"<tr>{cells}</tr>";
        if (!isError)
        {
            return mainRow;
        }

        var facts = new[]
        {
            ("Código de error", FirstReportValue(sourceRow, "error_code", "codigo")),
            ("Mensaje", Value(sourceRow, "mensaje")),
            ("Detalle", Value(sourceRow, "detalle_error")),
            ("Acción / justificación", FirstReportValue(sourceRow, "justificacion", "accion_recomendada")),
            ("Solicitud", $"{Value(sourceRow, "metodo")} {Value(sourceRow, "ruta")}".Trim()),
            ("Correlación técnica", Value(sourceRow, "correlacion_tecnica"))
        };
        var factHtml = string.Join("", facts.Where(x => !string.IsNullOrWhiteSpace(x.Item2) && x.Item2 != "—")
            .Select(x => $"<div class='detailFact'><small>{Html(x.Item1)}</small><strong>{Html(x.Item2)}</strong></div>"));
        var technical = Value(sourceRow, "detalle_tecnico");
        var technicalHtml = technical == "—" ? string.Empty : $"<pre>{Html(technical)}</pre>";
        return mainRow + $"<tr class='detailRow'><td colspan='{Math.Max(1, columns.Count)}'><details class='errorDetails'><summary>Ver diagnóstico del error</summary><div class='detailGrid'>{factHtml}</div>{technicalHtml}</details></td></tr>";
    }

    private static bool IsReportErrorRow(
        Dictionary<string, string> row
    )
    {
        return IsNegative(Value(row, "resultado"))
           || Value(row, "error_code") != "—";
    }

    private static string FirstReportValue(
        Dictionary<string, string> row,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            var value = Value(row, key);
            if (!string.IsNullOrWhiteSpace(value) && value != "—")
            {
                return value;
            }
        }
        return "—";
    }

    private string BuildReportFailureHtml(
        string title,
        string errorCode,
        string summary,
        string userAction,
        string technicalDetails,
        DateTimeOffset? from,
        DateTimeOffset? to
    )
    {
        var safeTechnical = SanitizeReportTechnicalDetails(technicalDetails);
        return $"<!doctype html><html lang='es'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><style>body{{font-family:Inter,Segoe UI,Arial,sans-serif;margin:0;padding:32px;background:#f8fafc;color:#172033}}main{{max-width:980px;margin:auto;background:#fff;border:1px solid #e2e8f0;border-radius:20px;padding:28px;box-shadow:0 18px 45px rgba(15,23,42,.08)}}h1{{margin:0 0 6px}}.meta{{color:#64748b;font-size:12px}}.failure{{margin:20px 0;border:1px solid #fecaca;background:#fff7f7;border-radius:16px;padding:18px;color:#7f1d1d}}.code{{display:inline-block;background:#7f1d1d;color:#fff;border-radius:999px;padding:5px 10px;font-weight:700;font-size:12px}}.action{{border-left:4px solid #2563eb;background:#eff6ff;border-radius:12px;padding:14px;color:#1e3a8a}}details{{margin-top:18px;border:1px solid #cbd5e1;border-radius:14px;padding:12px;background:#f8fafc}}summary{{cursor:pointer;font-weight:700}}pre{{white-space:pre-wrap;overflow-wrap:anywhere;background:#0f172a;color:#e2e8f0;padding:14px;border-radius:10px;max-height:420px;overflow:auto;font-size:11px}}</style></head><body><main><h1>{Html(title)}</h1><div class='meta'>Ejecución registrada por SATAxis · Período {Html(FormatDate(from))} a {Html(FormatDate(to))}</div><section class='failure'><span class='code'>{Html(errorCode)}</span><h2>No se pudo generar el reporte</h2><p>{Html(summary)}</p></section><section class='action'><strong>Acción recomendada</strong><p>{Html(string.IsNullOrWhiteSpace(userAction) ? "Revise el detalle técnico y vuelva a ejecutar luego de corregir la causa." : userAction)}</p></section><details><summary>Ver diagnóstico técnico para soporte</summary><pre>{Html(safeTechnical)}</pre></details></main></body></html>";
    }

    private static ExecutionFailureDescriptor DescribeReportFailure(
        Exception exception
    )
    {
        if (exception is SataxisExecutionException known)
        {
            return new ExecutionFailureDescriptor(
                known.ErrorCode,
                SafeReportErrorText(known.Message, "No se pudo completar el reporte."),
                known.Retryable,
                SafeReportErrorText(known.UserAction, "Revise la configuración y vuelva a ejecutar."),
                SanitizeReportTechnicalDetails(known.ToString()));
        }

        var root = exception.GetBaseException();
        return new ExecutionFailureDescriptor(
            "RPT_GENERATION_FAILED",
            SafeReportErrorText(root.Message, "No se pudo completar la generación del reporte."),
            false,
            "Revise filtros, permisos y disponibilidad de datos. Use la correlación y el diagnóstico del historial si necesita soporte.",
            SanitizeReportTechnicalDetails(exception.ToString()));
    }

    private static string SafeReportErrorText(
        string? value,
        string fallback
    )
    {
        var text = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        text = SanitizeReportTechnicalDetails(text);
        return text.Length <= 1200 ? text : text[..1200] + "…";
    }

    private static string SanitizeReportTechnicalDetails(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Sin detalle técnico adicional.";
        }
        var text = value.Replace("\u0000", string.Empty, StringComparison.Ordinal);
        text = Regex.Replace(text, @"(?i)(password|pwd|token|secret|authorization|api[-_]?key)\s*[:=]\s*([^;\s,}]+)", "$1=[PROTEGIDO]");
        text = Regex.Replace(text, @"(?i)(User ID|UID)\s*=\s*([^;]+)", "$1=[PROTEGIDO]");
        return text.Length <= 12000 ? text : text[..12000] + "\n… detalle truncado …";
    }

    private static string BuildCsv(
        IReadOnlyList<Dictionary<string, string>> rows,
        IReadOnlyList<string> columns,
        string code = ""
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', columns.Select(column => HumanReportColumn(code, column)).Select(Csv)));
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(';', columns.Select(c => Csv(DisplayReportValue(Value(row, c))))));
        }
        return sb.ToString();
    }

    private static string ReportKpiLabel(string key) =>
        key.Equals("Personas", StringComparison.OrdinalIgnoreCase) ? "Identidades" : key;

    private static string BuildText(
        string title,
        IReadOnlyList<Dictionary<string, string>> rows,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> kpis,
        string code = ""
    )
    {
        var sb = new StringBuilder();
        sb.AppendLine(title);
        sb.AppendLine(new string('=', title.Length));
        foreach (var kpi in kpis)
        {
            sb.AppendLine($"{ReportKpiLabel(kpi.Key)}: {kpi.Value}");
        }
        sb.AppendLine();
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(" | ", columns.Select(c =>
            {
                var cell = Value(row, c)
                    .Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n')
                    .Replace("\n", " | ", StringComparison.Ordinal);
                return $"{HumanReportColumn(code, c)}: {cell}";
            })));
        }
        return sb.ToString();
    }

    private static IQueryable<T> ApplyCreatedRange<T>(
        IQueryable<T> query,
        DateTimeOffset? from,
        DateTimeOffset? to
    )
        where T : BaseEntity
    {
        if (from.HasValue)
        {
            query = query.Where(x => x.CreatedAt >= from.Value);
        }
        if (to.HasValue)
        {
            query = query.Where(x => x.CreatedAt <= to.Value);
        }
        return query;
    }


    private static CertificationReportScopeSnapshot ParseCertificationReportScope(
        string? scopeSnapshotJson
    )
    {
        if (string.IsNullOrWhiteSpace(scopeSnapshotJson))
        {
            return new CertificationReportScopeSnapshot();
        }
        try
        {
            return JsonSerializer.Deserialize<CertificationReportScopeSnapshot>(scopeSnapshotJson, CertificationReportJsonOptions)
                   ?? new CertificationReportScopeSnapshot();
        }
        catch (JsonException)
        {
            return new CertificationReportScopeSnapshot();
        }
    }

    private static T? ParseCertificationSnapshot<T>(
        string? json
    )
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<T>(json, CertificationReportJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string CertificationTargetKindLabel(
        string? value
    )
    {
        return value switch
        {
            CertificationAccessKinds.TechnicalRole => "Rol Técnico",
            CertificationAccessKinds.TechnicalPermission => "Permiso Técnico",
            CertificationAccessKinds.PlatformAccount => "Cuenta de plataforma",
            CertificationAccessKinds.AccountDiscovery => "Cobertura de descubrimiento de Cuentas",
            _ => FirstText(value, "Acceso técnico")
        };
    }

    private static string CertificationMaterializationModeLabel(
        string? value
    )
    {
        return value switch
        {
            TechnicalRoleMaterializationModes.LogicalContainer => "Contenedor lógico",
            TechnicalRoleMaterializationModes.PlatformEntitlement => "Acceso físico de plataforma",
            _ => FirstText(value, "No aplica")
        };
    }

    private static string CertificationTargetScopeLabel(
        string? value
    )
    {
        return value switch
        {
            TechnicalRoleOperationTargetScopes.RoleOnly => "Sólo el Rol Técnico",
            TechnicalRoleOperationTargetScopes.ContentsOnly => "Sólo contenidos",
            TechnicalRoleOperationTargetScopes.RoleAndContents => "Rol Técnico y contenidos",
            _ => "No aplica"
        };
    }

    private static IReadOnlyDictionary<Guid, bool> ParseCertificationEvidenceAvailability(
        string? evidenceSourcesJson
    )
    {
        if (string.IsNullOrWhiteSpace(evidenceSourcesJson))
        {
            return new Dictionary<Guid, bool>();
        }
        try
        {
            var sources = JsonSerializer.Deserialize<List<CertificationReportEvidenceSource>>(evidenceSourcesJson, CertificationReportJsonOptions)
                          ?? new List<CertificationReportEvidenceSource>();
            return sources
                .Where(x => x.ConnectorId != Guid.Empty)
                .GroupBy(x => x.ConnectorId)
                .ToDictionary(x => x.Key, x => x.Any(source => source.IsAvailable));
        }
        catch (JsonException)
        {
            return new Dictionary<Guid, bool>();
        }
    }

    private static string CertificationCoverageKey(
        long runId,
        long personId,
        long? applicationId,
        long? technicalPlatformId
    )
    {
        return $"{runId}|{personId}|{applicationId?.ToString() ?? "—"}|{technicalPlatformId?.ToString() ?? "—"}";
    }

    private static IReadOnlyList<string> CertificationHierarchyPaths(
        CertificationPersonContextSnapshot? person
    )
    {
        if (person is null)
        {
            return Array.Empty<string>();
        }
        var assignments = person.FormalAssignments ?? Array.Empty<CertificationFormalAssignmentContext>();
        var roles = person.LaborRoles ?? Array.Empty<CertificationLaborRoleContext>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var placedRoleIds = new HashSet<long>();

        foreach (var assignment in assignments.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.AssignmentId))
        {
            var organizationPath = assignment.OrganizationPath is { Count: > 0 }
                ? string.Join(" > ", assignment.OrganizationPath.Select(x => x.Name))
                : "Unidad organizativa no informada";
            var positionName = FirstText(assignment.PositionName, "Posición no informada");
            var matchingRoles = roles.Where(role => CertificationRoleMatchesAssignment(role, assignment, assignments.Count)).ToList();
            if (matchingRoles.Count == 0)
            {
                paths.Add($"{organizationPath} > {positionName} > Rol Laboral no informado");
                continue;
            }

            foreach (var role in matchingRoles)
            {
                placedRoleIds.Add(role.LaborRoleId);
                paths.Add($"{organizationPath} > {positionName} > {FirstText(role.Name, "Rol Laboral no informado")}");
            }
        }

        foreach (var role in roles.Where(role => role.Origins.Any(origin =>
                     origin.Type.Equals(CertificationLaborRoleOriginTypes.Additional, StringComparison.OrdinalIgnoreCase))))
        {
            placedRoleIds.Add(role.LaborRoleId);
            paths.Add($"Fuera de la jerarquía organizacional > Roles Laborales adicionales > {FirstText(role.Name, "Rol Laboral no informado")}");
        }

        foreach (var role in roles.Where(role => !placedRoleIds.Contains(role.LaborRoleId)))
        {
            paths.Add($"Contexto organizativo no determinado > Roles Laborales sin posición determinada > {FirstText(role.Name, "Rol Laboral no informado")}");
        }

        if (paths.Count == 0)
        {
            paths.Add("Unidad organizativa no informada > Posición no informada > Rol Laboral no informado");
        }
        return paths.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool CertificationRoleMatchesAssignment(
        CertificationLaborRoleContext role,
        CertificationFormalAssignmentContext assignment,
        int formalAssignmentCount
    )
    {
        var regularOrigins = role.Origins.Where(origin =>
            !origin.Type.Equals(CertificationLaborRoleOriginTypes.Additional, StringComparison.OrdinalIgnoreCase)).ToList();
        if (regularOrigins.Count == 0)
        {
            return role.Origins.Count == 0 && formalAssignmentCount == 1;
        }
        var lastOrganizationName = assignment.OrganizationPath.LastOrDefault()?.Name ?? string.Empty;
        return regularOrigins.Any(origin =>
        {
            if (origin.Type.Equals(CertificationLaborRoleOriginTypes.Position, StringComparison.OrdinalIgnoreCase))
            {
                return origin.SourceId == assignment.PositionId;
            }
            if (!origin.Type.Equals(CertificationLaborRoleOriginTypes.OrganizationalContext, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (formalAssignmentCount == 1)
            {
                return true;
            }
            return !string.IsNullOrWhiteSpace(origin.SourceName)
                   && origin.SourceName.Contains(assignment.PositionName, StringComparison.OrdinalIgnoreCase)
                   && origin.SourceName.Contains(lastOrganizationName, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static string CertificationOrganizationPaths(
        CertificationPersonContextSnapshot? person
    )
    {
        return JoinCertificationValues(person?.FormalAssignments.Select(assignment =>
            assignment.OrganizationPath is { Count: > 0 }
                ? string.Join(" > ", assignment.OrganizationPath.Select(x => x.Name))
                : "Unidad organizativa no informada"));
    }

    private static string CertificationPrimaryPositionName(
        CertificationPersonContextSnapshot? person
    )
    {
        return FirstText(person?.FormalAssignments
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.AssignmentId)
            .Select(x => x.PositionName)
            .FirstOrDefault(), "—");
    }

    private static string CertificationPositionNames(
        CertificationPersonContextSnapshot? person
    )
    {
        return JoinCertificationValues(person?.FormalAssignments.Select(x => x.PositionName));
    }

    private static string CertificationLaborRoleNames(
        CertificationPersonContextSnapshot? person
    )
    {
        return JoinCertificationValues(person?.LaborRoles.Select(x => x.Name));
    }

    private static string JoinCertificationValues(
        IEnumerable<string?>? values
    )
    {
        if (values is null)
        {
            return "—";
        }
        var result = values
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return result.Count == 0 ? "—" : string.Join("\u001F", result);
    }

    private sealed class CertificationReportScopeSnapshot
    {
        public List<CertificationPersonContextSnapshot> PersonContexts { get; init; } = new();
        public List<CertificationReportScopeApplication> TechnicalScopeApplications { get; init; } = new();
    }

    private sealed class CertificationReportScopeApplication
    {
        public long? TechnicalPlatformId { get; init; }
        public string TechnicalPlatformName { get; init; } = "Plataforma no identificada";
        public long BusinessApplicationId { get; init; }
        public string ApplicationName { get; init; } = "Aplicación no identificada";
        public List<Guid> ConnectorIds { get; init; } = new();
    }

    private sealed class CertificationReportEvidenceSource
    {
        public Guid ConnectorId { get; init; }
        public bool? EvidenceAvailable { get; init; }
        public string Status { get; init; } = string.Empty;
        public bool IsAvailable => EvidenceAvailable ??
            (Status.Equals(ConnectorRunStatuses.Completed, StringComparison.OrdinalIgnoreCase)
             || Status.Equals(ConnectorRunStatuses.CompletedWithWarnings, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<string> SplitOperationalDescription(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Array.Empty<string>();
        }
        var parts = value.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !string.IsNullOrWhiteSpace(x) && x != "—")
            .Take(4)
            .ToList();
        return parts;
    }

    private static bool HasUsefulCertificationRows(
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        return rows.Any(HasUsefulCertificationRow);
    }

    private static bool HasUsefulCertificationRow(
        Dictionary<string, string> row
    )
    {
        var person = Value(row, "persona");
        var application = Value(row, "aplicacion");
        var access = FirstText(Value(row, "acceso"), Value(row, "rol_permiso"));
        var account = Value(row, "cuenta");
        var technicalPlatform = Value(row, "plataforma_tecnica");
        var genericAccess = new[] { "Acceso", "Acceso real evaluado", "Acceso operativo evaluado", "Objeto de acceso no informado", "Cuenta sin rol/permiso informado" };
        if (!IsHollowReportValue(person)
            && !person.Contains("no identific", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("sin identidad", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("pendiente de vinculación", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("pendiente de vinculacion", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("resumen de campaña", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("resumen de campania", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!IsHollowReportValue(account) && !account.Contains("sin cuenta", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!IsHollowReportValue(technicalPlatform) && !technicalPlatform.Contains("sin plataforma técnica", StringComparison.OrdinalIgnoreCase) && !technicalPlatform.Contains("no informado", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (!IsHollowReportValue(application) && !application.Contains("sin aplicación", StringComparison.OrdinalIgnoreCase) && !application.Contains("sin aplicacion", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return !IsHollowReportValue(access) && !genericAccess.Any(x => access.Equals(x, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHollowReportValue(
        string? value
    )
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length == 0 || text == "—" || text == "-" || text.Equals("null", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasUsefulRemediationIdentity(
        Dictionary<string, string> row
    )
    {
        var person = Value(row, "persona");
        if (!person.Equals("—", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("no identificada", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("sin identificar", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("pendiente de vinculación", StringComparison.OrdinalIgnoreCase)
            && !person.Contains("pendiente de vinculacion", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var access = Value(row, "rol_permiso");
        return Value(row, "cuenta") != "—" || Value(row, "plataforma_tecnica") != "—" || Value(row, "aplicacion") != "—" || (!access.Equals("—", StringComparison.OrdinalIgnoreCase) && !access.Equals("Acceso no conforme", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsNamedPersonValue(
        string? value
    )
    {
        return !string.IsNullOrWhiteSpace(value)
           && !value.Equals("—", StringComparison.OrdinalIgnoreCase)
           && !value.Contains("no identificada", StringComparison.OrdinalIgnoreCase)
           && !value.Contains("sin identificar", StringComparison.OrdinalIgnoreCase)
           && !value.Contains("sin identidad", StringComparison.OrdinalIgnoreCase);
    }

    private static List<Dictionary<string, string>> DeduplicateReportRows(
        List<Dictionary<string, string>> rows,
        params string[] columns
    )
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Dictionary<string, string>>();
        foreach (var row in rows)
        {
            var key = string.Join("|", columns.Select(column => Value(row, column)));
            if (!seen.Add(key))
            {
                continue;
            }
            result.Add(row);
        }
        return result;
    }

    private static List<Dictionary<string, string>> ApplyReportFilters(
        List<Dictionary<string, string>> rows,
        IReadOnlyDictionary<string, string> filters,
        string reportCode
    )
    {
        rows = ApplyFieldFilters(rows, filters, reportCode);
        foreach (var filter in filters.Where(x => !IsIgnoredFilter(x.Key) && !string.IsNullOrWhiteSpace(x.Value)))
        {
            var key = filter.Key.Trim();
            var needle = filter.Value.Trim();
            if (reportCode.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
                && key.Equals("search", StringComparison.OrdinalIgnoreCase))
            {
                var searchColumns = new[] { "accion", "usuario", "solicitado_por", "autor_motivo", "entidad", "registro", "campos_modificados", "antes", "despues", "mensaje", "cambio", "codigo" };
                rows = rows.Where(row => searchColumns.Any(column =>
                    AccentInsensitiveText.Contains(Value(row, column), needle))).ToList();
                continue;
            }
            if (reportCode.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase)
                && key.Equals("resultado", StringComparison.OrdinalIgnoreCase))
            {
                rows = rows.Where(row => MatchesCertificationResult(row, needle)).ToList();
                continue;
            }
            var columns = ReportFilterColumnAliases.TryGetValue(key, out var aliases) ? aliases : new[] { key };
            var selectedValues = ReadReportFilterValues(needle);
            var candidatesByColumn = columns.Select(column =>
            {
                var schema = ReportColumnSchemaCatalog.TryResolve(reportCode, column, out var resolved) ? resolved : null;
                return (Column: column, Candidates: selectedValues
                        .SelectMany(selected => FilterCandidates(selected, schema?.ValueDomain))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray(),
                    Exact: IsExactReportFilter(reportCode, column, schema));
            }).ToArray();
            rows = rows.Where(row => candidatesByColumn.Any(column =>
                MatchesReportFilter(Value(row, column.Column), column.Candidates, column.Exact))).ToList();
        }
        return rows;
    }

    private static IReadOnlyList<string> ReadReportFilterValues(string value)
    {
        if (!value.TrimStart().StartsWith("[", StringComparison.Ordinal)) return [value];
        try
        {
            var parsed = JsonSerializer.Deserialize<string[]>(value);
            return parsed is { Length: > 0 }
                ? parsed.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray()
                : [];
        }
        catch (JsonException)
        {
            return [value];
        }
    }

    private static List<Dictionary<string, string>> ApplyEntityIdFilters(
        List<Dictionary<string, string>> rows,
        IReadOnlyDictionary<string, string> filters,
        params (string Filter, string Column)[] mappings)
    {
        foreach (var (filter, column) in mappings)
        {
            var selectedId = TryGuidFilter(filters, filter);
            if (!selectedId.HasValue) continue;
            var expected = selectedId.Value.ToString();
            rows = rows.Where(row => Value(row, column).Split(',', StringSplitOptions.TrimEntries)
                .Contains(expected, StringComparer.OrdinalIgnoreCase)).ToList();
        }
        return rows;
    }

    private static List<Dictionary<string, string>> ApplyFieldFilters(
        List<Dictionary<string, string>> rows,
        IReadOnlyDictionary<string, string> filters,
        string reportCode
    )
    {
        foreach (var filter in filters.Where(x => (x.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase) || x.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase)) && !string.IsNullOrWhiteSpace(x.Value)))
        {
            var key = filter.Key[(filter.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase) ? 7 : 6)..];
            var needle = filter.Value.Trim();
            if (reportCode.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase)
                && key.Equals("resultado", StringComparison.OrdinalIgnoreCase))
            {
                rows = rows.Where(row => MatchesCertificationResult(row, needle)).ToList();
                continue;
            }
            var schema = ReportColumnSchemaCatalog.TryResolve(reportCode, key, out var resolved) ? resolved : null;
            if (schema?.ValueKind is ReportValueKind.Date or ReportValueKind.DateTime)
            {
                rows = rows.Where(row => MatchesReportDateFilter(Value(row, key), needle)).ToList();
                continue;
            }
            var candidates = FilterCandidates(needle, schema?.ValueDomain).ToArray();
            var exact = IsExactReportFilter(reportCode, key, schema);
            var selectedEntity = filter.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase)
                && IsNamedEntityReportColumn(reportCode, key);
            rows = rows.Where(row => selectedEntity
                ? MatchesNamedEntityReportColumn(Value(row, key), needle)
                : MatchesReportFilter(Value(row, key), candidates, exact)).ToList();
        }
        return rows;
    }

    private static bool IsIgnoredFilter(
        string key
    )
    {
        return key.StartsWith("column_", StringComparison.OrdinalIgnoreCase)
           || key.Equals("sortBy", StringComparison.OrdinalIgnoreCase)
           || key.Equals("sortDir", StringComparison.OrdinalIgnoreCase)
           || key.Equals("reportTimeZone", StringComparison.OrdinalIgnoreCase)
           || key.Equals("catalogScope", StringComparison.OrdinalIgnoreCase)
           || key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
           || key.Equals("dateFrom", StringComparison.OrdinalIgnoreCase)
           || key.Equals("dateTo", StringComparison.OrdinalIgnoreCase)
           || key.Equals("personId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("businessApplicationId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("person_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("organization_unit_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("organization_unit_type_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("cost_center_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("position_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("labor_role_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("technical_platform_public_id", StringComparison.OrdinalIgnoreCase)
           || key.Equals("selectedColumns", StringComparison.OrdinalIgnoreCase)
           || key.Equals("sourceCode", StringComparison.OrdinalIgnoreCase)
           || key.Equals("customReportName", StringComparison.OrdinalIgnoreCase)
           || key.Equals("campaignName", StringComparison.OrdinalIgnoreCase)
           || key.Equals("campaignId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("certificationCampaignId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("runId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("certificationCampaignRunId", StringComparison.OrdinalIgnoreCase)
           || key.Equals("limit", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesReportFilter(string value, string needle) =>
        MatchesReportFilter(value, FilterCandidates(needle, null), false);

    private static bool MatchesCertificationResult(Dictionary<string, string> row, string selected) =>
        Value(row, "resultado_codigo").Equals(selected, StringComparison.OrdinalIgnoreCase)
        || Value(row, "resultado").Equals(selected, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesReportDateFilter(string value, string filter)
    {
        var bounds = filter.Split("..", StringSplitOptions.None);
        if (bounds.Length > 2) throw new ArgumentException("El rango de fecha del reporte no es válido.");
        static DateOnly? ParseBound(string bound)
        {
            if (string.IsNullOrWhiteSpace(bound)) return null;
            if (DateOnly.TryParseExact(bound.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed)) return parsed;
            throw new ArgumentException("La fecha del filtro del reporte debe tener formato AAAA-MM-DD.");
        }
        var from = ParseBound(bounds[0]);
        var to = bounds.Length == 2 ? ParseBound(bounds[1]) : from;
        if ((!from.HasValue && !to.HasValue) || (from.HasValue && to.HasValue && from > to))
            throw new ArgumentException("El rango de fecha del reporte no es válido.");
        return value.Length >= 10
               && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                   DateTimeStyles.None, out var date)
               && (!from.HasValue || date >= from.Value)
               && (!to.HasValue || date <= to.Value);
    }

    private static bool MatchesReportFilter(
        string value,
        IEnumerable<string> candidates,
        bool exact
    )
    {
        return candidates.Any(candidate => exact
            ? AccentInsensitiveText.Equals(value, candidate)
            : AccentInsensitiveText.Contains(value, candidate));
    }

    private static bool IsNamedEntityReportColumn(string reportCode, string key)
    {
        if (reportCode.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase)
            && key.Equals("unidad_organizativa", StringComparison.OrdinalIgnoreCase)) return false;
        return (reportCode.Equals("ORG_STRUCTURE", StringComparison.OrdinalIgnoreCase)
                && key.Equals("tipo", StringComparison.OrdinalIgnoreCase))
            || (key.ToLowerInvariant() is "persona" or "empresa" or "unidad_organizativa"
                or "tipo_unidad_organizativa" or "centro_costo" or "posicion_principal"
                or "puesto" or "rol_laboral" or "plataforma_tecnica" or "aplicacion");
    }

    private static bool MatchesNamedEntityReportColumn(string value, string selectedName) =>
        value.Trim().Equals(selectedName.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsExactReportFilter(string reportCode, string column, ReportColumnSchema? schema)
    {
        if (reportCode.Equals("ORG_STRUCTURE", StringComparison.OrdinalIgnoreCase)
            && column.Equals("tipo", StringComparison.OrdinalIgnoreCase)) return true;
        if (reportCode.Equals("ORG_PERSONNEL_BY_POSITION", StringComparison.OrdinalIgnoreCase)
            && (column is "unidad_organizativa" or "tipo_unidad_organizativa" or "centro_costo")) return true;
        if (reportCode.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase)
            && (column.Equals("resultado_solicitud", StringComparison.OrdinalIgnoreCase)
                || column.Equals("accion", StringComparison.OrdinalIgnoreCase))) return true;
        if (schema is null) return false;
        if (schema.ValueKind is ReportValueKind.Boolean or ReportValueKind.Number) return true;
        return schema.ValueDomain is { } domain
            && domain is not ReportValueDomain.AccessComparison;
    }

    private static bool IsActiveReportValue(string value) =>
        value.Equals("Activo", StringComparison.OrdinalIgnoreCase)
        || value.Equals("Active", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> FilterCandidates(
        string value,
        ReportValueDomain? domain
    )
    {
        yield return value;
        if (domain.HasValue)
        {
            if (domain.Value == ReportValueDomain.AuditAction)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { value };
                foreach (var alias in AuditActionCatalog.ExpandFilterAliases(value))
                {
                    if (seen.Add(alias)) yield return alias;
                    if (ReportPresentationCatalogs.TryGet(ReportValueDomain.AuditAction, alias, out var aliasLabel) && seen.Add(aliasLabel))
                        yield return aliasLabel;
                }
                if (ReportPresentationCatalogs.TryGet(ReportValueDomain.AuditAction, value, out var translatedLabel))
                {
                    if (seen.Add(translatedLabel)) yield return translatedLabel;
                    foreach (var alias in AuditActionCatalog.ExpandFilterAliases(translatedLabel))
                    {
                        if (seen.Add(alias)) yield return alias;
                    }
                }
                yield break;
            }
            if (ReportPresentationCatalogs.TryGet(domain.Value, value, out var label)) yield return label;
            yield break;
        }
        foreach (var label in ReportPresentationCatalogs.LabelsForRawValue(value))
        {
            yield return label;
        }

        switch ((value ?? string.Empty).Trim().ToUpperInvariant())
        {
            case "SUCCESS": yield return "Correcto"; yield return "Completado"; yield return "Completada"; break;
            case "FAILED": yield return "Error"; yield return "Fallido"; yield return "Fallida"; break;
            case "ACTIVE": yield return "Activo"; yield return "Activa"; break;
            case "INACTIVE": yield return "Inactivo"; yield return "Inactiva"; break;
            case "TERMINATED": yield return "Baja"; yield return "Terminado"; yield return "Terminated"; break;
            case "HIGH": yield return "Alta"; yield return "Alto"; break;
            case "CRITICAL": yield return "Crítica"; yield return "Crítico"; break;
            case "MEDIUM": yield return "Media"; yield return "Medio"; break;
            case "LOW": yield return "Baja"; yield return "Bajo"; break;
            case "MATRIX": yield return "Matriz"; break;
            case "CONNECTOR": yield return "Conector"; break;
            case "RUNNING": yield return "En ejecución"; break;
            case "COMPLETED": yield return "Completado"; yield return "Completada"; yield return "Cerrada"; break;
            case "CLOSED": yield return "Cerrado"; yield return "Cerrada"; break;
            case "CREATED": yield return "Creada"; break;
            case "PENDINGEXECUTION": yield return "Pendiente de ejecución"; break;
            case "EXECUTED": yield return "Ejecutada"; break;
            case "VERIFIED": yield return "Verificada"; break;
            case "TRUE": yield return "Sí"; yield return "Con privilegio"; break;
            case "FALSE": yield return "No"; yield return "Sin privilegio"; break;
        }
    }

    private static string EffectiveReportCode(
        string code,
        IReadOnlyDictionary<string, string> filters
    )
    {
        return ReportSourcePermissions.ResolveCode(code, filters.GetValueOrDefault("sourceCode"));
    }


    private static Guid? TryGuidFilter(
        IReadOnlyDictionary<string, string> filters,
        params string[] keys
    )
    {
        Guid? selected = null;
        foreach (var key in keys)
        {
            if (!filters.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value)) continue;
            if (Guid.TryParse(value, out var guid))
            {
                if (selected.HasValue && selected.Value != guid)
                    throw new ArgumentException($"Los filtros de identificador {string.Join(", ", keys)} no pueden señalar entidades distintas.");
                selected = guid;
                continue;
            }
            if (key.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
                || key.EndsWith("_public_id", StringComparison.OrdinalIgnoreCase)
                || key.Equals("run", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"El filtro '{key}' debe contener un identificador válido.");
        }
        return selected;
    }

    private static int ReportLimit(
        IReadOnlyDictionary<string, string> filters
    )
    {
        var limit = 500;
        if (filters.TryGetValue("limit", out var limitText) && int.TryParse(limitText, out var requestedLimit))
        {
            limit = Math.Clamp(requestedLimit, 1, 10000);
        }
        return limit;
    }

    private static IReadOnlyList<string> PreferredColumnsFor(
        string code
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        if (normalized == "APPROVAL_HISTORY")
            return "fecha_solicitud accion solicitante recurso decision resultado_solicitud politica nivel designado decisor fecha_decision justificacion observaciones contexto_afectado ciclo fecha_resolucion solicitud comentario tipo_recurso recurso_id nombre_solicitante email_solicitante solicitante_id origen niveles_requeridos niveles_resueltos tipo_designado designado_id decisor_id nombre_decisor email_decisor codigo_recurso codigo_politica decisiones_requeridas decisiones_aprobadas causa_bloqueo".Split(' ');
        if (normalized == "AUD_LOGIN")
        {
            return new List<string> { "fecha", "usuario", "accion", "resultado", "ip", "codigo", "correlacion_tecnica" };
        }
        if (normalized == "AUD_ACTIVITY")
        {
            return new List<string>
            {
                "fecha", "accion", "usuario", "solicitado_por", "entidad", "registro",
                "motivo", "resultado", "categoria", "campos_modificados", "antes", "despues",
                "cambio", "modulo", "severidad", "mensaje",
                "detalle_error", "error_code", "metodo", "ruta", "fuente",
                "tipo_evento", "codigo", "autor_motivo", "tarea_origen", "correlacion_tecnica"
            };
        }
        if (normalized == "LOAD_EVENTS")
        {
            return new List<string> { "fecha", "usuario", "accion", "mensaje", "resultado", "codigo", "correlacion_tecnica" };
        }
        if (normalized == "PLATFORM_CHANGE_EVIDENCE")
        {
            return new List<string> { "fecha", "finalizado", "tarea", "cola", "correlacion_tecnica", "persona", "legajo", "cuenta", "cuenta_resuelta", "id_externo_cuenta", "codigo_conector", "conector", "plataforma", "operacion", "codigo_permiso", "permiso", "recurso", "referencia_recurso", "identidad_recurso", "destino", "estado", "resultado", "verificacion", "detalle_resultado", "detalle_verificacion", "error", "huella_operacion", "fuente" };
        }
        if (normalized.Contains("CERT") && !normalized.Contains("DEV"))
        {
            return new List<string>
        {
            "campaña", "tipo_fila", "plataforma_tecnica", "aplicacion", "unidad_organizativa", "posiciones_laborales", "roles_laborales",
            "persona", "legajo", "cuenta", "tipo_objetivo", "codigo_objetivo", "objetivo_certificable", "modo_materializacion",
            "alcance_consulta", "rol_solicitado", "cantidad_cuentas_evaluadas", "cantidad_capacidades_efectivas", "capacidades_efectivas",
            "resultado", "estado_evidencia", "motivo_cobertura", "hallazgo", "severidad", "decision", "accion_recomendada", "estado_remediacion",
            "evidencia", "version_evaluacion"
        };
        }
        if (normalized.Contains("DEV"))
        {
            return new List<string> { "detectado", "desvio", "tipo", "severidad", "estado", "persona", "legajo", "cuenta", "plataforma_tecnica", "aplicacion", "rol_permiso", "descripcion", "recomendacion", "resultado_comparacion", "evidencia_fecha", "origen", "evidencia", "deteccion" };
        }
        if (normalized.Contains("REM") || normalized.Contains("RMD"))
        {
            return new List<string> { "certificacion", "remediacion", "persona", "legajo", "cuenta", "plataforma_tecnica", "aplicacion", "rol_permiso", "tipo_evento", "estado", "accion_recomendada", "resultado", "evidencia", "detalle_excepcion", "justificacion", "vence" };
        }
        if (normalized == "ORG_PERSONNEL_BY_POSITION")
        {
            return new List<string> { "legajo", "persona", "email", "empresa", "unidad_organizativa", "tipo_unidad_organizativa", "sucursal", "centro_costo", "posicion_principal", "posiciones_laborales", "roles_laborales", "cuentas", "estado_laboral", "alta", "baja", "relaciones_completas" };
        }
        if (normalized == "LIST_PERSONS")
        {
            return new List<string> { "nombre", "notas", "posicion_principal", "legajo", "email", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_APPLICATIONS")
        {
            return new List<string> { "nombre", "codigo", "procesos_negocio", "criticidad", "tareas_pendientes", "estado" };
        }
        if (normalized is "LIST_AGILE_TRIBES" or "LIST_AGILE_CHAPTERS" or "LIST_AGILE_GUILDS")
        {
            return new List<string> { "nombre", "codigo", "responsable", "identidades_vigentes", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_AGILE_SQUADS")
        {
            return new List<string> { "nombre", "codigo", "tribe", "dueno_producto", "lider_tecnico", "responsable_funcional", "identidades_vigentes", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_AGILE_ROLES")
        {
            return new List<string> { "nombre", "codigo", "configuraciones", "identidades_vigentes", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_AGILE_ROLE_CONFIGURATIONS")
        {
            return new List<string> { "rol_agile", "codigo_rol_agile", "tipo_estructura", "estructura", "acceso_tecnico", "identidades_vigentes", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_AGILE_OVERVIEW")
        {
            return new List<string> { "nombre", "codigo", "tipo", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_ORGANIZATION_UNITS")
        {
            return new List<string> { "nombre", "codigo", "tipo", "responsable", "tareas_pendientes", "estado" };
        }
        if (normalized is "LIST_ORGANIZATION_UNIT_TYPES" or "LIST_BUSINESS_PROCESSES" or "LIST_COST_CENTERS")
        {
            return new List<string> { "nombre", "codigo", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_POSITIONS")
        {
            return new List<string> { "nombre", "codigo", "criticidad", "responsable", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_LABOR_ROLES")
        {
            return new List<string> { "nombre", "codigo", "criticidad", "modificado", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_TECHNICAL_PLATFORMS")
        {
            return new List<string> { "nombre", "codigo", "tipo", "responsable_tecnico", "responsable_funcional", "responsable_seguridad", "criticidad", "tareas_pendientes", "estado" };
        }
        if (normalized is "LIST_TECHNICAL_ROLES" or "LIST_TECHNICAL_PERMISSIONS")
        {
            return new List<string> { "nombre", "codigo", "plataforma_tecnica", "aplicacion", "conector", "criticidad", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_ACCOUNTS")
        {
            return new List<string> { "cuenta", "legajo", "plataforma_tecnica", "tipo", "dominio", "persona", "clasificacion", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_TECHNICAL_CONNECTIONS")
        {
            return new List<string> { "nombre", "codigo", "tipo", "plataforma_tecnica", "cantidad_conectores", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_CONNECTORS")
        {
            return new List<string> { "nombre", "codigo", "tipo", "plataforma_tecnica", "conexion", "ambiente", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_SYS_USERS")
        {
            return new List<string> { "nombre", "usuario", "email", "roles_asignados", "tipo", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_SYS_GROUPS")
        {
            return new List<string> { "nombre", "codigo", "origen", "creado", "modificado", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_SYS_ROLES")
        {
            return new List<string> { "nombre", "codigo", "tipo", "asignaciones", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_ACCESS_CHANGE_TASKS")
        {
            return new List<string> { "operacion", "id_publico", "accion", "entidad", "progreso", "creado", "inicio", "estado" };
        }
        if (normalized == "LIST_ACCESS_REMEDIATION_TASKS")
        {
            return new List<string> { "operacion", "numero_tarea", "persona", "cuenta", "aplicacion", "acceso", "creado", "vencimiento", "ejecutada", "verificada", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_ACTION_GOVERNANCE_POLICIES")
        {
            return new List<string> { "nombre", "codigo", "entidad", "operacion", "modo_ejecucion", "requisitos", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_ACCESS_GOVERNANCE_POLICIES")
        {
            return new List<string> { "nombre", "codigo", "alcance", "requisitos", "otorgamiento", "revocacion", "creado", "modificado", "criticidad", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_CERTIFICATION_CAMPAIGNS")
        {
            return new List<string> { "nombre", "codigo", "tipo", "modo_ejecucion", "creado", "modificado", "tareas_pendientes", "estado" };
        }
        if (normalized == "LIST_CERTIFICATION_RUNS")
        {
            return new List<string> { "campaña", "codigo_campaña", "run_id", "modo_ejecucion", "inicio_ejecucion", "fin_ejecucion", "items_evaluados", "desvios_detectados", "estado" };
        }
        if (normalized == "LIST_ACCESS_DEVIATIONS")
        {
            return new List<string> { "deteccion", "tipo", "persona", "cuenta", "plataforma_tecnica", "aplicacion", "acceso", "criticidad", "detectado", "estado" };
        }
        if (normalized == "LIST_ACCESS_POLICY_EXCEPTIONS")
        {
            return new List<string> { "persona", "cuenta", "justificacion", "vencimiento", "creado", "estado" };
        }
        if (normalized == "ORG_STRUCTURE")
        {
            return new List<string> { "tipo", "codigo", "nombre", "padre", "estado" };
        }
        if (normalized == "EXPECTED_MODEL")
        {
            return new List<string> { "puesto", "plataforma_tecnica", "aplicacion", "tipo", "acceso_esperado", "mecanismo_asignacion", "objeto_tecnico", "conector", "comando_consulta", "comando_alta", "comando_baja", "comando_validacion", "comando_reversion", "modo_aplicacion", "requerido", "criticidad", "estado" };
        }
        if (normalized.Contains("SOD"))
        {
            return new List<string> { "regla", "persona", "cuenta", "plataforma_tecnica", "severidad", "estado", "detalle", "detectado" };
        }
        return new List<string> { "persona", "legajo", "cuenta", "plataforma_tecnica", "aplicacion", "roles_esperados", "permisos_esperados", "roles_observados", "permisos_observados", "comparacion_accesos", "esperado_calculado_al", "evidencia_desde", "evidencia_fecha", "estado_evidencia", "evidencia", "privilegiada", "tecnica", "huerfana", "estado", "tipo" };
    }

    private static string ReportSummaryFor(
        string code
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        if (normalized == "APPROVAL_HISTORY")
        {
            return "Historial de solicitudes de aprobación, políticas aplicadas, niveles, usuarios y grupos designados, decisiones y resultado de cada solicitud.";
        }
        if (normalized.Contains("CERT") && !normalized.Contains("DEV"))
        {
            return "Informe gerencial de certificación: presenta cada objetivo físico certificable una sola vez, con sus capacidades efectivas explicativas, Plataforma Técnica, Aplicación, Unidad Organizativa, Posición, Rol Laboral y Identidad dentro del alcance, incluidos los casos sin accesos aplicables y las Cuentas sin Identidad.";
        }
        if (normalized.Contains("DEV"))
        {
            return "Detalle operativo de desvíos reales de certificación o reconciliación, con severidad, responsable funcional y recomendación de tratamiento.";
        }
        if (normalized.Contains("REM") || normalized.Contains("RMD"))
        {
            return "Seguimiento de tareas de remediación, avance de ejecución, evidencia registrada, vencimientos y resultado operativo.";
        }
        if (normalized.Contains("SOD"))
        {
            return "Conflictos de segregación de funciones detectados sobre identidades, cuentas, Plataformas Técnicas y reglas incompatibles.";
        }
        if (normalized == "LIST_PERSONS")
        {
            return "Listado de Identidades con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_APPLICATIONS")
        {
            return "Listado de Aplicaciones con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_TRIBES")
        {
            return "Listado de Tribes con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_SQUADS")
        {
            return "Listado de Squads con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_CHAPTERS")
        {
            return "Listado de Chapters con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_GUILDS")
        {
            return "Listado de Guilds con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_ROLES")
        {
            return "Listado de Roles Agile con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_ROLE_CONFIGURATIONS")
        {
            return "Listado de Configuraciones de Roles Agile con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_AGILE_OVERVIEW")
        {
            return "Listado de la Vista Agile con los filtros, el orden y las columnas visibles aplicados en la estructura transversal.";
        }
        if (normalized == "LIST_ORGANIZATION_UNITS")
        {
            return "Listado de Unidades organizativas con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_ORGANIZATION_UNIT_TYPES")
        {
            return "Listado de Tipos de unidad con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_BUSINESS_PROCESSES")
        {
            return "Listado de Procesos de negocio con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_COST_CENTERS")
        {
            return "Listado de Centros de costo con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_POSITIONS")
        {
            return "Listado de Posiciones laborales con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_LABOR_ROLES")
        {
            return "Listado de Roles laborales con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_TECHNICAL_PLATFORMS")
        {
            return "Listado de Plataformas técnicas con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_TECHNICAL_ROLES")
        {
            return "Listado de Roles técnicos con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_TECHNICAL_PERMISSIONS")
        {
            return "Listado de Permisos técnicos con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_ACCOUNTS")
        {
            return "Listado de Cuentas con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_TECHNICAL_CONNECTIONS")
        {
            return "Listado de Conexiones técnicas con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_CONNECTORS")
        {
            return "Listado de Conectores con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_SYS_USERS")
        {
            return "Listado de Usuarios del sistema con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_SYS_GROUPS")
        {
            return "Listado de Grupos de acceso del sistema con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_SYS_ROLES")
        {
            return "Listado de Roles de acceso del sistema con los filtros, el orden y las columnas visibles aplicados en el catálogo.";
        }
        if (normalized == "LIST_ACCESS_CHANGE_TASKS")
        {
            return "Listado de Tareas de cambios de modelo con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_ACCESS_REMEDIATION_TASKS")
        {
            return "Listado de Tareas de cambios de acceso con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_ACTION_GOVERNANCE_POLICIES")
        {
            return "Listado de Políticas de gobierno de cambios con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_ACCESS_GOVERNANCE_POLICIES")
        {
            return "Listado de Políticas de gobierno de accesos con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_CERTIFICATION_CAMPAIGNS")
        {
            return "Listado de Procesos de certificación con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_CERTIFICATION_RUNS")
        {
            return "Listado de Campañas ejecutadas con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_ACCESS_DEVIATIONS")
        {
            return "Listado de Desvíos detectados con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized == "LIST_ACCESS_POLICY_EXCEPTIONS")
        {
            return "Listado de Excepciones de acceso con los filtros, el orden y las columnas visibles aplicados.";
        }
        if (normalized.Contains("AUD"))
        {
            return "Trazabilidad funcional de acciones del sistema, usuarios, resultados, módulos, rutas y correlación técnica.";
        }
        if (normalized == "PLATFORM_CHANGE_EVIDENCE")
        {
            return "Evidencia persistida de operaciones reales ejecutadas por el Worker, con tarea, correlación, Cuenta, Conector, Permiso Técnico, Recurso Técnico, resultado y verificación sobre la plataforma de destino.";
        }
        if (normalized.Contains("LOAD"))
        {
            return "Eventos de carga de datos, lecturas de conectores y procesos con resultado y volumen procesado.";
        }
        if (normalized.Contains("ORG"))
        {
            return "Vista organizativa con estructura, identidades, posiciones, unidades organizativas configurables y estado laboral.";
        }
        if (normalized.Contains("EXPECTED"))
        {
            return "Detalle trazable del modelo esperado por Posición Laboral y Rol Laboral, con Roles Técnicos, Permisos Técnicos, conector y operaciones realmente configuradas.";
        }
        return "Reporte real de accesos e identidades con cuentas, Plataformas Técnicas, aplicaciones, roles, permisos y exposición de privilegios.";
    }

    private static string ReportNoteFor(
        string code
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        if (IsOperationalAccessReport(normalized))
        {
            return "El esperado se calcula al consultar desde el modelo vigente, con sus estados y vigencias. "
                + "El observado proviene de la última evidencia operativa disponible de certificación, sincronización o verificación. "
                + "No representa un corte histórico común. Sin evidencia suficiente no se confirma ausencia ni conformidad. "
                + "Los Permisos incluyen capacidades derivadas del catálogo de Roles; la comparación usa los objetivos físicos.";
        }
        if (normalized.Contains("CERT") && !normalized.Contains("DEV"))
        {
            return "La estructura organizativa, las Identidades, los objetivos físicos y sus capacidades efectivas se leen de la instantánea congelada de la ejecución. Las capacidades explican criticidad y procedencia, pero no incrementan los ítems ni los contadores. Los accesos fuera del alcance técnico no se incorporan al reporte.";
        }
        if (normalized == "PLATFORM_CHANGE_EVIDENCE")
        {
            return "Las filas provienen exclusivamente de sataxis.PlatformAccessChangeEvidence. El contexto se lee de la evidencia estructurada guardada por el Worker y no de nombres de grupos de comandos.";
        }
        if (normalized.Contains("LOAD"))
        {
            return "Los eventos se construyen desde cargas operativas, lecturas de conectores y auditoría funcional; no se generan filas sintéticas.";
        }
        if (normalized.Contains("ORG"))
        {
            return "El detalle se obtiene desde la estructura organizativa y las identidades cargadas en la base operativa.";
        }
        if (normalized.Contains("EXPECTED"))
        {
            return "La información proviene de relaciones persistidas de Posiciones, Roles Laborales, Roles Técnicos y Permisos Técnicos. Los comandos no configurados se muestran como tales y no se inventan operaciones.";
        }
        return "El detalle queda trazado contra datos operativos guardados en SATAxis y respeta filtros de fecha y campos visibles.";
    }

    private static string ReportOperationalContextFor(
        string code,
        IReadOnlyList<Dictionary<string, string>> rows
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        if (!(normalized.Contains("CERT") || normalized.Contains("REM") || normalized.Contains("RMD")))
        {
            return string.Empty;
        }
        if (rows.Count == 0)
        {
            return "Contexto operativo: no hubo filas para los filtros seleccionados. El reporte queda preparado para usar datos reales de SATAxis y de las plataformas conectadas cuando existan ejecuciones o remediaciones.";
        }

        var technicalPlatforms = DistinctReportValues(rows, "plataforma_tecnica", "technicalplatform", "plataforma", "platform", "sistema", "system").Take(6).ToList();
        var applications = DistinctReportValues(rows, "aplicacion", "application").Take(6).ToList();
        var reportedEvidenceSources = DistinctReportValues(rows, "fuentes_ejecucion")
            .SelectMany(value => value.Split(" || ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();
        var connectors = (reportedEvidenceSources.Count > 0
                ? reportedEvidenceSources
                : DistinctReportValues(rows, "conector", "connector", "origen_acceso", "origen", "fuente"))
            .Take(6)
            .ToList();
        var accessObjects = DistinctReportValues(rows, "rol_permiso", "acceso", "permiso", "roles", "permisos", "perfil")
            .Where(x => !x.Equals("Sin accesos aplicables", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var people = DistinctPrimaryReportValues(rows, "legajo", "persona").ToList();
        var accessRemediationTasks = rows.Count(HasLinkedRemediation);
        var incompleteEvidenceRows = rows.Where(row =>
            Value(row, "estado_evidencia").Equals("Incompleta", StringComparison.OrdinalIgnoreCase)).ToList();
        var availableEvidenceRows = rows.Except(incompleteEvidenceRows).ToList();
        var noEvidence = incompleteEvidenceRows.Count > 0 && availableEvidenceRows.Count == 0;
        var partialEvidence = incompleteEvidenceRows.Count > 0 && availableEvidenceRows.Count > 0;
        var availablePlatforms = DistinctReportValues(availableEvidenceRows, "plataforma_tecnica", "technicalplatform", "plataforma", "platform", "sistema", "system").Take(6).ToList();
        var incompletePlatforms = DistinctReportValues(incompleteEvidenceRows, "plataforma_tecnica", "technicalplatform", "plataforma", "platform", "sistema", "system").Take(6).ToList();

        var prefix = normalized.Contains("REM") || normalized.Contains("RMD")
            ? "Contexto operativo de remediación"
            : "Contexto operativo de certificación";
        var evidenceDescription = noEvidence
            ? "ninguna fuente aportó evidencia disponible; los accesos dependientes quedaron no evaluables."
            : partialEvidence
                ? "se evaluó únicamente la información respaldada por evidencia disponible; lo dependiente de fuentes incompletas quedó no evaluable."
                : "la evidencia disponible permitió comparar la información esperada de SATAxis con las plataformas alcanzadas.";
        var platformEvidence = new List<string>();
        if (availablePlatforms.Count > 0)
        {
            platformEvidence.Add($"Plataformas Técnicas con evidencia disponible: {JoinReportPreview(availablePlatforms)}.");
        }
        if (incompletePlatforms.Count > 0)
        {
            platformEvidence.Add($"Plataformas Técnicas con evidencia incompleta: {JoinReportPreview(incompletePlatforms)}.");
        }
        if (platformEvidence.Count == 0 && technicalPlatforms.Count == 0)
        {
            platformEvidence.Add("Sin Plataforma Técnica aplicable.");
        }

        return $"{prefix}: {evidenceDescription} {string.Join(" ", platformEvidence)} Aplicaciones incluidas en el alcance: {JoinReportPreview(applications)}. Fuentes de evidencia informadas: {JoinEvidenceSourcePreview(connectors)}. Roles/permisos incluidos en el detalle: {accessObjects.Count}. Identidades alcanzadas: {people.Count}. Remediaciones vinculadas: {accessRemediationTasks}.";
    }

    private static string CertificationEvidenceSourceNames(
        string? evidenceSourcesJson
    )
    {
        if (string.IsNullOrWhiteSpace(evidenceSourcesJson))
        {
            return string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(evidenceSourcesJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in document.RootElement.EnumerateArray())
            {
                var name = CertificationEvidenceSourceValue(source, "ConnectorName")
                    ?? CertificationEvidenceSourceValue(source, "ConnectorCode");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name.Trim());
                }
            }

            return string.Join(" || ", names);
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static string? CertificationEvidenceSourceValue(
        JsonElement source,
        string propertyName
    )
    {
        if (source.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        foreach (var property in source.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }

    private static IEnumerable<string> DistinctReportValues(
        IReadOnlyList<Dictionary<string, string>> rows,
        params string[] keys
    )
    {
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            foreach (var key in keys)
            {
                var value = Value(row, key).Trim();
                if (string.IsNullOrWhiteSpace(value) || value == "—" || value == "-" || value.Equals("Sin remediación", StringComparison.OrdinalIgnoreCase) || value.Equals("Sin remediacion", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (values.Add(value))
                {
                    yield return value;
                }
            }
        }
    }

    private static IEnumerable<string> DistinctPrimaryReportValues(
        IReadOnlyList<Dictionary<string, string>> rows,
        params string[] keys
    )
    {
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            foreach (var key in keys)
            {
                var value = Value(row, key).Trim();
                if (string.IsNullOrWhiteSpace(value)
                    || value == "—"
                    || value == "-"
                    || value.Contains("no identificada", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("sin identificar", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("cuenta sin identidad", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("pendiente de vinculación", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (values.Add(value))
                {
                    yield return value;
                }
                break;
            }
        }
    }

    private static bool IsCorrectCertificationResult(
        Dictionary<string, string> row
    )
    {
        var code = Value(row, "resultado_codigo");
        if (code != "—")
        {
            return code.Equals(CertificationAccessComparisonResults.Compliant, StringComparison.OrdinalIgnoreCase);
        }
        return IsPositive(Value(row, "resultado")) || Value(row, "resultado").Equals("Aprobado", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCertificationWithoutDeviationResult(
        Dictionary<string, string> row
    )
    {
        var code = Value(row, "resultado_codigo");
        if (code != "—")
        {
            return code.Equals(CertificationAccessComparisonResults.Compliant, StringComparison.OrdinalIgnoreCase)
                   || code.Equals(CertificationAccessComparisonResults.NotApplicable, StringComparison.OrdinalIgnoreCase);
        }

        return IsCorrectCertificationResult(row);
    }

    private static bool IsCertificationDeviationResult(
        Dictionary<string, string> row
    )
    {
        var code = Value(row, "resultado_codigo");
        if (code != "—")
        {
            return code.Equals(CertificationAccessComparisonResults.Missing, StringComparison.OrdinalIgnoreCase)
                   || code.Equals(CertificationAccessComparisonResults.Excess, StringComparison.OrdinalIgnoreCase)
                   || code.Equals(CertificationAccessComparisonResults.Forbidden, StringComparison.OrdinalIgnoreCase)
                   || code.Equals(CertificationAccessComparisonResults.Orphan, StringComparison.OrdinalIgnoreCase)
                   || code.Equals(CertificationAccessComparisonResults.Unmapped, StringComparison.OrdinalIgnoreCase);
        }

        return !IsCorrectCertificationResult(row) && !IsNotEvaluableCertificationResult(row);
    }

    private static bool IsNotEvaluableCertificationResult(
        Dictionary<string, string> row
    )
    {
        var code = Value(row, "resultado_codigo");
        if (code != "—")
        {
            return code.Equals(CertificationAccessComparisonResults.NotEvaluable, StringComparison.OrdinalIgnoreCase);
        }
        return ContainsAny(Value(row, "resultado"), "No evaluable", "Esperando evidencia", "Awaiting evidence")
               || ContainsAny(Value(row, "hallazgo"), "No evaluable", "Falta de evidencia");
    }

    private static bool HasLinkedRemediation(
        Dictionary<string, string> row
    )
    {
        var remediationStatus = Value(row, "estado_remediacion");
        if (remediationStatus != "—")
        {
            return !remediationStatus.Equals("Sin remediación", StringComparison.OrdinalIgnoreCase)
                   && !remediationStatus.Equals("Sin remediacion", StringComparison.OrdinalIgnoreCase);
        }

        return ContainsAny(Value(row, "estado"), "Remediada", "Remediado", "Verificada", "Cerrada", "Excepción", "Excepcion");
    }

    private static string JoinReportPreview(
        IReadOnlyList<string> values
    )
    {
        return values.Count == 0 ? "—" : string.Join(", ", values);
    }

    private static string JoinEvidenceSourcePreview(
        IReadOnlyList<string> values
    )
    {
        return values.Count == 0 ? "—" : string.Join("; ", values);
    }

    private static string TranslateCertificationComparisonResult(
        string? result
    )
    {
        return (result ?? string.Empty) switch
    {
        CertificationAccessComparisonResults.Compliant => "Conforme",
        CertificationAccessComparisonResults.Missing => "Faltante",
        CertificationAccessComparisonResults.Excess => "Excesivo",
        CertificationAccessComparisonResults.Forbidden => "Prohibido",
        CertificationAccessComparisonResults.Orphan => "Huérfano",
        CertificationAccessComparisonResults.Unmapped => "Sin mapear",
        CertificationAccessComparisonResults.NotApplicable => "No aplica",
        CertificationAccessComparisonResults.NotEvaluable => "No evaluable",
        _ => string.IsNullOrWhiteSpace(result) ? "Pendiente" : result
    };
    }

    private static string TranslateRemediationStatus(
        string? status
    )
    {
        return (status ?? string.Empty) switch
    {
        AccessRemediationStatuses.Created => "Creada",
        AccessRemediationStatuses.PendingApproval => "Pendiente de aprobación",
        AccessRemediationStatuses.Approved => "Aprobada",
        AccessRemediationStatuses.Rejected => "Rechazada",
        AccessRemediationStatuses.PendingExecution => "Pendiente de ejecución",
        AccessRemediationStatuses.Running => "En ejecución",
        AccessRemediationStatuses.Executed => "Ejecutada",
        AccessRemediationStatuses.VerificationPending => "Pendiente de verificación",
        AccessRemediationStatuses.Verified => "Verificada",
        AccessRemediationStatuses.Closed => "Cerrada",
        AccessRemediationStatuses.Failed => "Con error",
        AccessRemediationStatuses.Cancelled => "Cancelada",
        _ => string.IsNullOrWhiteSpace(status) ? "Pendiente" : status
    };
    }

    private static string TranslateAccessDeviationStatus(
        string? status
    )
    {
        return (status ?? string.Empty) switch
    {
        AccessDeviationStatuses.Open => "Abierto",
        AccessDeviationStatuses.InReview => "En revisión",
        AccessDeviationStatuses.PendingRemediation => "Pendiente de remediación",
        AccessDeviationStatuses.Remediated => "Remediado",
        AccessDeviationStatuses.FalsePositive => "Falso positivo",
        AccessDeviationStatuses.AcceptedRisk => "Riesgo aceptado",
        AccessDeviationStatuses.Closed => "Cerrado",
        _ => StatusLabel(status)
    };
    }

    private static string FindingLabel(
        string? type,
        string? status
    )
    {
        if (string.Equals(type, AccessDeviationTypes.UnknownExternalAccess, StringComparison.Ordinal))
        {
            return "Acceso externo sin correlación";
        }
        var value = ((type ?? string.Empty) + " " + (status ?? string.Empty)).ToLowerInvariant();
        if (value.Contains("sod"))
        {
            return "Exceso de privilegios";
        }
        if (value.Contains("unauthorized") || value.Contains("revoked"))
        {
            return "Acceso indebido detectado";
        }
        if (value.Contains("missing"))
        {
            return "Rol requerido faltante";
        }
        if (value.Contains("terminated"))
        {
            return "Usuario dado de baja con acceso";
        }
        if (value.Contains("orphan"))
        {
            return "Cuenta huérfana";
        }
        if (value.Contains("matrix") || value.Contains("mismatch"))
        {
            return "Fuera del perfil esperado";
        }
        if (value.Contains("remediation"))
        {
            return "Rol no justificado";
        }
        return "Rol no justificado";
    }

    private static string TranslateAuditAction(
        string? action
    )
    {
        return (action ?? string.Empty) switch
    {
        "CertificationProcessExecuted" => "Campaña de certificación ejecutada",
        "ReportGenerated" => "Reporte generado",
        "ReportDeleted" => "Reporte eliminado",
        "RemediationExecuted" => "Remediación ejecutada",
        "LoginSuccess" => "Inicio de sesión correcto",
        "LoginFailed" => "Inicio de sesión fallido",
        _ => string.IsNullOrWhiteSpace(action) ? "Acción registrada" : action
    };
    }

    private static string TranslateResult(
        string? result
    )
    {
        return (result ?? string.Empty) switch
    {
        "Success" => "Correcto",
        "Completed" => "Correcto",
        "Failed" => "Error",
        _ => string.IsNullOrWhiteSpace(result) ? "—" : result
    };
    }

    private static string ImportResultLabel(
        string? status
    )
    {
        var value = status ?? string.Empty;
        if (ContainsAny(value, "Failed", "Error", "ValidatedWithErrors"))
        {
            return "Error";
        }
        if (ContainsAny(value, "Warning", "CompletedWithWarnings"))
        {
            return "Correcto con advertencias";
        }
        if (ContainsAny(value, "Completed", "Committed", "ReadyToCommit", "Parsed", "Validated"))
        {
            return "Correcto";
        }
        if (ContainsAny(value, "Running", "Pending", "Uploaded", "Validating"))
        {
            return "En proceso";
        }
        return string.IsNullOrWhiteSpace(status) ? "—" : status;
    }

    private static string StatusLabel(
        string? status
    )
    {
        return (status ?? string.Empty) switch
    {
        "Active" => "Activo",
        "Inactive" => "Inactivo",
        "Terminated" => "Baja",
        "Closed" => "Cerrado",
        "Completed" => "Completado",
        "Running" => "En ejecución",
        "Pending" => "Pendiente",
        _ => string.IsNullOrWhiteSpace(status) ? "—" : status
    };
    }

    private static string AccountTypeLabel(
        string? accountType
    )
    {
        return (accountType ?? string.Empty) switch
    {
        "Named" => "Personal",
        "Technical" => "Técnica",
        "Service" => "Servicio",
        _ => string.IsNullOrWhiteSpace(accountType) ? "—" : accountType
    };
    }

    private static string SeverityLabel(
        string? value
    )
    {
        return (value ?? string.Empty) switch
    {
        "Critical" => "Crítica",
        "High" => "Alta",
        "Medium" => "Media",
        "Low" => "Baja",
        _ => string.IsNullOrWhiteSpace(value) ? "—" : value
    };
    }

    private static IReadOnlyDictionary<string, string> ParseReportFilters(
        string? json
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("Los filtros del reporte deben ser un objeto JSON.");
            }
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? string.Empty : prop.Value.ToString();
            }
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("Los filtros del reporte no contienen un JSON válido.", exception);
        }
        return result;
    }

    private static IReadOnlyList<string> ReadSelectedColumns(
        IReadOnlyDictionary<string, string> filters
    )
    {
        return filters.TryGetValue("selectedColumns", out var value) ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : Array.Empty<string>();
    }

    private static string NormalizeReportFormat(
        string value
    )
    {
        var text = (value ?? "HTML").Trim().ToUpperInvariant();
        return text is "CSV" or "JSON" or "TXT" or "EXCEL" or "PDF" or "HTML" ? text : "HTML";
    }

    private static string ReportContentType(
        string format
    )
    {
        return format switch
    {
        "CSV" => "text/csv; charset=utf-8",
        "JSON" => "application/json; charset=utf-8",
        "TXT" => "text/plain; charset=utf-8",
        "EXCEL" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "PDF" => "text/html; charset=utf-8",
        _ => "text/html; charset=utf-8"
    };
    }

    private static string TitleFromCode(
        string code
    )
    {
        var normalized = (code ?? string.Empty).ToUpperInvariant();
        return normalized switch
        {
            "APPROVAL_HISTORY" => "Solicitudes de aprobación",
            "AUD_LOGIN" => "Auditoría de login y sesiones",
            "AUD_ACTIVITY" => "Auditoría de actividad",
            "LOAD_EVENTS" => "Eventos de carga y conectores",
            "PLATFORM_CHANGE_EVIDENCE" => "Cambios ejecutados y evidencia de plataforma",
            "CERT_CAMPAIGN_RESULTS" => "Resultados de campañas de certificación",
            "CERT_DEVIATIONS" => "Desvíos detectados en certificación",
            "RMD_REMEDIATIONS" => "Remediaciones y seguimiento",
            "ORG_PERSONNEL_BY_POSITION" => "Personal por puesto y rol laboral",
            "LIST_PERSONS" => "Listado de Identidades",
            "LIST_APPLICATIONS" => "Listado de Aplicaciones",
            "LIST_AGILE_TRIBES" => "Listado de Tribes",
            "LIST_AGILE_SQUADS" => "Listado de Squads",
            "LIST_AGILE_CHAPTERS" => "Listado de Chapters",
            "LIST_AGILE_GUILDS" => "Listado de Guilds",
            "LIST_AGILE_ROLES" => "Listado de Roles Agile",
            "LIST_AGILE_ROLE_CONFIGURATIONS" => "Listado de Configuraciones de Roles Agile",
            "LIST_AGILE_OVERVIEW" => "Listado de Vista Agile",
            "LIST_ORGANIZATION_UNITS" => "Listado de Unidades organizativas",
            "LIST_ORGANIZATION_UNIT_TYPES" => "Listado de Tipos de unidad",
            "LIST_BUSINESS_PROCESSES" => "Listado de Procesos de negocio",
            "LIST_COST_CENTERS" => "Listado de Centros de costo",
            "LIST_POSITIONS" => "Listado de Posiciones laborales",
            "LIST_LABOR_ROLES" => "Listado de Roles laborales",
            "LIST_TECHNICAL_PLATFORMS" => "Listado de Plataformas técnicas",
            "LIST_TECHNICAL_ROLES" => "Listado de Roles técnicos",
            "LIST_TECHNICAL_PERMISSIONS" => "Listado de Permisos técnicos",
            "LIST_ACCOUNTS" => "Listado de Cuentas",
            "LIST_TECHNICAL_CONNECTIONS" => "Listado de Conexiones técnicas",
            "LIST_CONNECTORS" => "Listado de Conectores",
            "LIST_SYS_USERS" => "Listado de Usuarios del sistema",
            "LIST_SYS_GROUPS" => "Listado de Grupos de acceso del sistema",
            "LIST_SYS_ROLES" => "Listado de Roles de acceso del sistema",
            "LIST_ACCESS_CHANGE_TASKS" => "Listado de Tareas de cambios de modelo",
            "LIST_ACCESS_REMEDIATION_TASKS" => "Listado de Tareas de cambios de acceso",
            "LIST_ACTION_GOVERNANCE_POLICIES" => "Listado de Políticas de gobierno de cambios",
            "LIST_ACCESS_GOVERNANCE_POLICIES" => "Listado de Políticas de gobierno de accesos",
            "LIST_CERTIFICATION_CAMPAIGNS" => "Listado de Procesos de certificación",
            "LIST_CERTIFICATION_RUNS" => "Listado de Campañas ejecutadas",
            "LIST_ACCESS_DEVIATIONS" => "Listado de Desvíos detectados",
            "LIST_ACCESS_POLICY_EXCEPTIONS" => "Listado de Excepciones de acceso",
            "ORG_STRUCTURE" => "Estructura organizativa",
            "ACCESS_BY_PERSON" => "Accesos por identidad",
            "ACCESS_BY_TECHNICAL_PLATFORM" => "Accesos por Plataforma Técnica",
            "EXPECTED_MODEL" => "Modelo esperado de acceso — detalle trazable",
            "SOD_CONFLICTS" => "Conflictos SoD",
            _ when normalized.Contains("CERT") || normalized.Contains("CAMPAIGN") => "Informe ejecutivo de certificación",

            _ when normalized.Contains("REM") || normalized.Contains("RMD") => "Informe ejecutivo de remediación",
            _ when normalized.Contains("DEV") => "Reporte de desvíos",
            _ when normalized.Contains("AUD") => "Informe de auditoría funcional",
            _ when normalized.Contains("SOD") => "Reporte SoD y cumplimiento",
            _ => "Reporte de accesos e identidades"
        };
    }

    private static string HumanReportColumn(string code, string key) => ReportColumnSchemaCatalog.Resolve(code, key).Label;

    private static bool IsAvailableReportColumn(string code, string key) => !key.StartsWith("__", StringComparison.Ordinal)
        && ReportColumnSchemaCatalog.TryResolve(code, key, out _)
        && (!code.Equals("APPROVAL_HISTORY", StringComparison.OrdinalIgnoreCase) || ApprovalColumnLabels.ContainsKey(key));

    private static bool IsOperationalAccessReport(string code) => code.Equals("ACCESS_BY_PERSON", StringComparison.OrdinalIgnoreCase)
        || code.Equals("ACCESS_BY_TECHNICAL_PLATFORM", StringComparison.OrdinalIgnoreCase);

    private static bool IsDefaultReportColumn(string code, string key) => IsAvailableReportColumn(code, key)
        && (!IsOperationalAccessReport(code) || !(key.Equals("roles", StringComparison.OrdinalIgnoreCase)
            || key.Equals("permisos", StringComparison.OrdinalIgnoreCase)));

    private static string Value(
        Dictionary<string, string> row,
        string key
    )
    {
        if (row.TryGetValue(key, out var value))
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }
        var match = row.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        return match.Key is not null && !string.IsNullOrWhiteSpace(match.Value) ? match.Value : "—";
    }

    private static string PersonName(
        Person? person,
        string fallback = "—"
    )
    {
        return person is null ? fallback : string.IsNullOrWhiteSpace(person.FullName) ? person.EmployeeNumber : person.FullName;
    }

    private static string FirstText(
        params string?[] values
    )
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }
            var clean = value.Trim();
            if (clean == "—" || clean == "-" || clean.Equals("null", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            return clean;
        }
        return "—";
    }

    private static string JoinAccessNames(
        IEnumerable<string?> values
    )
    {
        var list = values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return list.Count == 0 ? "—" : string.Join(", ", list);
    }

    private static string AccessComparisonLabel(IEnumerable<string?> results)
    {
        var values = results
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasMissing = values.Contains(CertificationAccessComparisonResults.Missing);
        var hasExcess = values.Contains(CertificationAccessComparisonResults.Excess)
                        || values.Contains(CertificationAccessComparisonResults.Forbidden)
                        || values.Contains(CertificationAccessComparisonResults.Orphan)
                        || values.Contains(CertificationAccessComparisonResults.Unmapped);
        if (hasMissing && hasExcess) return "Faltantes y excedentes";
        if (hasMissing) return "Faltantes";
        if (hasExcess) return "Excedentes";
        if (values.Contains(CertificationAccessComparisonResults.NotEvaluable)) return "Sin evidencia suficiente";
        if (values.Contains(CertificationAccessComparisonResults.Compliant)) return "Correcto";
        if (values.Count > 0 && values.All(value => value.Equals(CertificationAccessComparisonResults.NotApplicable, StringComparison.OrdinalIgnoreCase))) return "No aplica";
        return "Sin comparación";
    }

    private static string JoinNames(
        IEnumerable<string?> values
    )
    {
        var list = values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        return list.Count == 0 ? "—" : string.Join(", ", list);
    }

    private static DateTimeOffset? EndOfDayIfDateOnly(
        DateTimeOffset? value
    )
    {
        if (!value.HasValue)
        {
            return null;
        }
        var date = value.Value;
        return date.TimeOfDay == TimeSpan.Zero ? date.AddDays(1).AddTicks(-1) : date;
    }

    private static bool WithinRange(
        DateTimeOffset? value,
        DateTimeOffset? from,
        DateTimeOffset? to
    )
    {
        if (!value.HasValue)
        {
            return !from.HasValue && !to.HasValue;
        }
        return (!from.HasValue || value.Value >= from.Value) && (!to.HasValue || value.Value <= to.Value);
    }

    private static bool ContainsAny(
        string? value,
        params string[] needles
    )
    {
        return needles.Any(needle => (value ?? string.Empty).Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPositive(
        string value
    )
    {
        return ContainsAny(value, "Sí", "Si", "Correcto", "Aprobado", "Completado", "Completada", "Success", "Verified", "Executed", "Activo", "Active");
    }

    private static bool IsNegative(
        string value
    )
    {
        return ContainsAny(value, "No", "Error", "Failed", "Fallido", "Fallida", "Revocado", "Revoked", "Con error");
    }

    private static int Number(
        string value
    )
    {
        return int.TryParse(value, out var number) ? number : 0;
    }

    private void LogPresentationPerformance(
        string reportCode,
        string output,
        int rowCount,
        int columnCount,
        TimeSpan elapsed)
    {
        _logger?.LogDebug(
            "Presentación canónica de reporte completada. Reporte={ReportCode}, salida={Output}, filas={Rows}, columnas={Columns}, celdas={Cells}, duraciónMs={ElapsedMilliseconds}",
            reportCode,
            output,
            rowCount,
            columnCount,
            (long)rowCount * columnCount,
            elapsed.TotalMilliseconds);
    }

    private TimeZoneInfo RequiredReportTimeZone()
    {
        return _reportTimeZone ?? throw new InvalidOperationException("La zona horaria general no fue cargada para generar el reporte.");
    }

    private string FormatDate(
        DateTimeOffset? value
    )
    {
        return value.HasValue
            ? SystemTimeZoneConversion.ToSystemTime(value.Value, RequiredReportTimeZone()).ToString("yyyy-MM-dd HH:mm:ss zzz")
            : "—";
    }
    private static string Html(
        string value
    )
    {
        return (value ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }
    private static string Csv(
        string value
    )
    {
        return "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
