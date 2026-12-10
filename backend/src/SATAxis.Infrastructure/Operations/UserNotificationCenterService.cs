using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using System.Globalization;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService(SataxisDbContext db, ICurrentSysUserService current, IAuditWriter? audit = null) : IUserNotificationCenterService
{
    private static readonly HashSet<string> NotificationKinds = new(StringComparer.Ordinal)
    {
        "ApprovalPending", "ApprovalResolved", "ProcessResult", CatalogModelNotice.StartedKind, CatalogModelNotice.ControlKind, CatalogModelNotice.AttentionKind, "ConnectorFailure", "ConnectorRecovery",
        "AccessExecutionResult", "AccessVerificationResult", AccessRemediationReasonPending.NotificationKind,
        OrganizationalNoticeContext.Kind
    };
    private static readonly HashSet<string> NotificationSeverities = new(StringComparer.Ordinal)
    {
        "Information", "Attention", "Success", "Warning", "Error"
    };
    private static readonly Expression<Func<UserNotification, string>> SortableTitle = row =>
        row.Occurrence.Kind == AccessRemediationReasonPending.NotificationKind && row.Occurrence.Title == "Ingreso de motivo"
            ? "Motivo requerido"
            : row.Occurrence.Kind == OrganizationalNoticeContext.Kind && row.Occurrence.Title == "Traslado efectivo"
                ? OrganizationalNoticeContext.MovementStartedTitle + (row.Occurrence.Reference == "" ? "" : ": " + row.Occurrence.Reference)
            : row.Occurrence.Kind == OrganizationalNoticeContext.Kind && row.Occurrence.Title == "Retorno efectivo"
                ? OrganizationalNoticeContext.ReturnStartedTitle + (row.Occurrence.Reference == "" ? "" : ": " + row.Occurrence.Reference)
            : row.Occurrence.Kind == "ConnectorFailure" && row.Occurrence.Title == "Falló la captura del Conector" ? "Captura de datos del Conector: finalizada con errores"
            : row.Occurrence.Kind == "ConnectorFailure" && row.Occurrence.Title == "Falló la sincronización del Conector" ? "Sincronización de datos del Conector: finalizada con errores"
            : row.Occurrence.Kind == "ConnectorRecovery" && row.Occurrence.Title == "Fallo de sincronización solucionado" ? "Sincronización de datos del Conector: recuperada"
            : row.Occurrence.Kind == "AccessVerificationResult" && row.Occurrence.Title == "Verificación del cambio finalizada" ? "Verificación de acceso registrada"
            : row.Occurrence.Kind == "AccessExecutionResult" && row.Occurrence.Title == "Cambio de acceso ejecutado" ? "Ejecución de acceso registrada"
            : row.Occurrence.Title;

    public Task<bool> CanUseCenterAsync(CancellationToken ct) => db.SysUsers.AsNoTracking().AnyAsync(user => user.PublicId == current.SysUserPublicId && user.IsActive, ct);
    public async Task<bool> CanConsultAccessChangesAsync(CancellationToken ct) => NotificationAccessPolicy.CanView(
        await new NotificationAccessPolicy(db, current).RolesAsync(await UserIdAsync(ct), ct), SysMenuPermissionsDocument.ChangeTasks);
    private async Task<long> UserIdAsync(CancellationToken ct)
    {
        var id = await db.SysUsers.AsNoTracking().Where(x => x.PublicId == current.SysUserPublicId && x.IsActive)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        return id ?? throw new UnauthorizedAccessException("La sesión no corresponde a un Usuario del Sistema activo.");
    }

    private async Task<IQueryable<UserNotification>> AuthorizedAsync(long userId, CancellationToken ct)
    {
        var query = db.UserNotifications.Include(x => x.Occurrence).Where(x => x.RecipientSysUserId == userId
            && !UnavailableModelResources.EntityTypes.Contains(x.Occurrence.ResourceType)
            && (x.Occurrence.ResourceType != nameof(ReportRun) || !db.ReportRuns.IgnoreQueryFilters().Any(report =>
                report.PublicId == x.Occurrence.ResourceId && ReportSourcePermissions.UnavailableReportCodes.Contains(report.ReportCode)))
            && (x.Occurrence.ResourceType != nameof(ReportDefinition) || !db.ReportDefinitions.IgnoreQueryFilters().Any(report =>
                report.PublicId == x.Occurrence.ResourceId && ReportSourcePermissions.UnavailableReportCodes.Contains(report.Code))));
        if (!await db.SysUsers.AnyAsync(user => user.Id == userId && user.IsActive, ct))
            return query.Where(_ => false);
        var roles = await new NotificationAccessPolicy(db, current).RolesAsync(userId, ct);
        var modules = await query.Select(x => x.Occurrence.PermissionModule).Distinct().ToListAsync(ct);
        var allowed = modules.Where(module => NotificationAccessPolicy.CanView(roles, module)).ToArray();
        var approvalNotices = query.Where(x => x.Occurrence.Kind == "ApprovalPending");
        var pendingIds = await ActionableApprovalIdsAsync(approvalNotices, userId, ct);
        var decidedIds = from notice in approvalNotices
                         join workflow in db.ApprovalWorkflows on notice.Occurrence.ApprovalWorkflowId equals (Guid?)workflow.PublicId
                         join decision in db.ApprovalWorkflowDecisions on workflow.Id equals decision.ApprovalWorkflowId
                         where decision.SysUserId == userId && decision.Level == notice.Occurrence.ApprovalLevel
                         select notice.Id;
        return query.Where(x => x.Occurrence.Kind != "ApprovalPending" && allowed.Contains(x.Occurrence.PermissionModule)
            || pendingIds.Contains(x.Id) || decidedIds.Contains(x.Id)
            || x.Occurrence.SourceType == RegisteredRunNotice.Source && x.Occurrence.EventKey.StartsWith(RegisteredRunNotice.Prefix)
                && x.Occurrence.ResourceId.HasValue && (x.Occurrence.ResourceType == nameof(ReportRun) || x.Occurrence.ResourceType == nameof(CertificationCampaignRun))
                && (x.Occurrence.Kind == "ProcessStarted" || x.Occurrence.Kind == "ProcessResult")
            || x.Occurrence.SourceType == "Execution" && x.Occurrence.EventKey.StartsWith(IndependentProcessNotice.Prefix)
                && x.Occurrence.ResourceId.HasValue && IndependentProcessNotice.ResourceTypes.Contains(x.Occurrence.ResourceType)
                && (x.Occurrence.Kind == "ProcessStarted" || x.Occurrence.Kind == "ProcessResult" || x.Occurrence.Kind == "ProcessControl" || x.Occurrence.Kind == "ProcessAttention")
            || x.Occurrence.SourceType == "LogicalAccountRequirement" && x.Occurrence.ResourceType == nameof(AccessDeviation)
                && x.Occurrence.ResourceId.HasValue && (x.Occurrence.Kind == "ProcessAttention" || x.Occurrence.Kind == "ProcessResult")
                && x.Occurrence.EventKey.StartsWith("logical-account:")
            || x.Occurrence.SourceType == ConnectorProcessNotice.Source && x.Occurrence.ResourceType == nameof(Connector)
                && x.Occurrence.ResourceId.HasValue && (x.Occurrence.Kind == "ProcessStarted" || x.Occurrence.Kind == "ProcessResult"
                    || x.Occurrence.Kind == "ProcessControl" || x.Occurrence.Kind == "ConnectorFailure" || x.Occurrence.Kind == "ConnectorRecovery")
                && (x.Occurrence.EventKey.StartsWith("connectorprocess:") || x.Occurrence.EventKey.StartsWith("queue:"))
            || x.Occurrence.Kind == OrganizationalNoticeContext.Kind && x.Occurrence.SourceType == OrganizationalNoticeContext.SourceType
            || (x.Occurrence.Kind == CatalogModelNotice.Kind || x.Occurrence.Kind == CatalogModelNotice.StartedKind || x.Occurrence.Kind == CatalogModelNotice.ControlKind || x.Occurrence.Kind == CatalogModelNotice.AttentionKind) && x.Occurrence.SourceType == CatalogModelNotice.SourceType
                && CatalogModelNotice.ResourceTypes.Contains(x.Occurrence.ResourceType) && x.Occurrence.ResourceId.HasValue
                && x.Occurrence.EventKey.StartsWith(CatalogModelNotice.Prefix)
            || x.Occurrence.Kind == CatalogModelNotice.ControlKind && x.Occurrence.SourceType == "Model"
                && x.Occurrence.ResourceType == nameof(ExecutionQueueItem) && x.Occurrence.ResourceId == x.Occurrence.SourceId
                && x.Occurrence.EventKey.StartsWith(CatalogControlNotice.RequestPrefix)
            || x.Occurrence.Kind == CatalogModelNotice.AttentionKind && x.Occurrence.SourceType == "Model"
                && x.Occurrence.ResourceType == nameof(ExecutionQueueItem) && x.Occurrence.ResourceId == x.Occurrence.SourceId
                && x.Occurrence.EventKey.StartsWith(CatalogRequestAttentionNotice.Prefix)
                || x.Occurrence.Kind == "ProcessResult" && x.Occurrence.SourceType == "Model"
                    && (x.Occurrence.ResourceType == nameof(ExecutionQueueItem) || x.Occurrence.ResourceType == nameof(ModelChangeRequest))
                    && x.Occurrence.ResourceId == x.Occurrence.SourceId
                    && x.Occurrence.EventKey.StartsWith(CatalogRequestAttentionNotice.FinalPrefix));
    }

    private IQueryable<UserNotification> Filter(IQueryable<UserNotification> query, NotificationSelectionRequest request)
    {
        query = query.Where(x => x.IsArchived == request.Archived);
        query = request.Read switch
        {
            "All" => query,
            "Read" => query.Where(x => x.IsRead),
            "Unread" => query.Where(x => !x.IsRead),
            _ => throw new InvalidOperationException("El filtro de lectura no es válido.")
        };
        var kind = request.Kind?.Trim();
        if (!string.IsNullOrEmpty(kind))
        {
            if (!NotificationKinds.Contains(kind)) throw new InvalidOperationException("El filtro de tipo de notificación no es válido.");
            query = query.Where(x => x.Occurrence.Kind == kind);
        }
        var severity = request.Severity?.Trim();
        if (!string.IsNullOrEmpty(severity))
        {
            if (!NotificationSeverities.Contains(severity)) throw new InvalidOperationException("El filtro de severidad no es válido.");
            query = query.Where(x => x.Occurrence.Severity == severity);
        }
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (search.Length > 200) throw new InvalidOperationException("La búsqueda no puede superar los 200 caracteres.");
            if (Guid.TryParse(search, out var notificationId))
                return query.Where(x => x.PublicId == notificationId || x.Occurrence.PublicId == notificationId);
            query = SqlServerTextSearch.WhereContains(query, search, db.Database.IsSqlServer(), x =>
                x.Occurrence.Kind == AccessRemediationReasonPending.NotificationKind && x.Occurrence.Title == "Ingreso de motivo"
                    ? "Motivo requerido"
                    : x.Occurrence.Kind == OrganizationalNoticeContext.Kind && x.Occurrence.Title == "Traslado efectivo"
                        ? OrganizationalNoticeContext.MovementStartedTitle + (x.Occurrence.Reference == "" ? "" : ": " + x.Occurrence.Reference)
                    : x.Occurrence.Kind == OrganizationalNoticeContext.Kind && x.Occurrence.Title == "Retorno efectivo"
                        ? OrganizationalNoticeContext.ReturnStartedTitle + (x.Occurrence.Reference == "" ? "" : ": " + x.Occurrence.Reference)
                    : x.Occurrence.Kind == "ConnectorFailure" && x.Occurrence.Title == "Falló la captura del Conector" ? "Captura de datos del Conector: finalizada con errores"
                    : x.Occurrence.Kind == "ConnectorFailure" && x.Occurrence.Title == "Falló la sincronización del Conector" ? "Sincronización de datos del Conector: finalizada con errores"
                    : x.Occurrence.Kind == "ConnectorRecovery" && x.Occurrence.Title == "Fallo de sincronización solucionado" ? "Sincronización de datos del Conector: recuperada"
                    : x.Occurrence.Kind == "AccessVerificationResult" && x.Occurrence.Title == "Verificación del cambio finalizada" ? "Verificación de acceso registrada"
                    : x.Occurrence.Kind == "AccessExecutionResult" && x.Occurrence.Title == "Cambio de acceso ejecutado" ? "Ejecución de acceso registrada"
                    : x.Occurrence.Title,
                x => x.Occurrence.Summary,
                x => x.Occurrence.Reference);
        }
        return query;
    }

    private async Task<IQueryable<UserNotification>> FilterAsync(
        IQueryable<UserNotification> query,
        NotificationSelectionRequest request,
        long userId,
        CancellationToken ct)
    {
        query = Filter(query, request);
        if (!request.RequiresAction) return query;
        var actionableIds = await ActionableNotificationIdsAsync(query, userId, ct);
        return query.Where(x => actionableIds.Contains(x.Id));
    }

    private async Task<long[]> ActionableNotificationIdsAsync(
        IQueryable<UserNotification> query,
        long userId,
        CancellationToken ct)
    {
        var approvals = await ActionableApprovalIdsAsync(query, userId, ct);
        var requirements = await query.Where(x => x.Occurrence.SourceType == "LogicalAccountRequirement")
            .Select(x => new { x.Id, x.Occurrence }).ToArrayAsync(ct);
        var requirementKeys = await LogicalAccountRequirementNotice.ActionableKeysAsync(db,
            requirements.Select(x => x.Occurrence).ToArray(), userId, ct);
        approvals = approvals.Concat(requirements.Where(x => requirementKeys.Contains(x.Occurrence.EventKey)).Select(x => x.Id)).ToArray();
        var notices = await query.Where(x => x.Occurrence.Kind == AccessRemediationReasonPending.NotificationKind)
            .Select(x => new { x.Id, x.Occurrence.SourceId, x.Occurrence.EventKey }).ToArrayAsync(ct);
        if (notices.Length == 0 || !(await GovernedOperationPermissions.LoadAsync(db, current, ct)).ExecuteAccess)
            return approvals;

        var ids = notices.Select(x => x.SourceId).Distinct().ToArray();
        var tasks = await db.AccessRemediationTasks.AsNoTracking().Where(AccessRemediationReasonPending.Candidates)
            .Where(x => ids.Contains(x.PublicId)).ToArrayAsync(ct);
        var active = await AccessRemediationProcessingQuery.Active(db, tasks.Select(x => x.Id).ToArray())
            .Select(x => x.EntityId!.Value).Distinct().ToArrayAsync(ct);
        var actionableKeys = tasks.Where(x => !active.Contains(x.Id) && AccessRemediationReasonPending.IsPending(x))
            .Select(AccessRemediationReasonPending.EventKey).ToHashSet(StringComparer.Ordinal);
        return approvals.Concat(notices.Where(x => actionableKeys.Contains(x.EventKey)).Select(x => x.Id)).ToArray();
    }

    private async Task<long[]> ActionableApprovalIdsAsync(
        IQueryable<UserNotification> query,
        long userId,
        CancellationToken ct)
    {
        var candidates = await (
            from notice in query
            join workflow in db.ApprovalWorkflows.AsNoTracking() on notice.Occurrence.ApprovalWorkflowId equals (Guid?)workflow.PublicId
            where notice.Occurrence.Kind == "ApprovalPending" && workflow.IsCurrent && workflow.Status == "Pending"
                && notice.Occurrence.ApprovalLevel == workflow.CurrentLevel
            select new { NotificationId = notice.Id, Workflow = workflow }).ToArrayAsync(ct);
        if (candidates.Length == 0) return [];

        var eligible = new HashSet<Guid>();
        var approval = new ApprovalWorkflowService(db, current);
        foreach (var workflow in candidates.Select(x => x.Workflow).DistinctBy(workflow => workflow.PublicId))
        {
            if (await approval.IsEligibleAsync(workflow, userId, ct))
                eligible.Add(workflow.PublicId);
        }
        return candidates
            .Where(x => eligible.Contains(x.Workflow.PublicId))
            .Select(x => x.NotificationId)
            .ToArray();
    }

    public async Task<NotificationPageDto> ListAsync(NotificationListRequest request, bool incremental, CancellationToken ct)
    {
        if (request.Page < 1 || request.PageSize < 1 || request.PageSize > 100)
            throw new InvalidOperationException("La página o el tamaño de página no son válidos.");
        var userId = await UserIdAsync(ct);
        var query = await FilterAsync(await AuthorizedAsync(userId, ct), request, userId, ct);
        var total = await query.CountAsync(ct);
        if (incremental && !string.IsNullOrWhiteSpace(request.Cursor))
        {
            var cursor = DecodeCursor(request.Cursor);
            query = query.Where(x => x.Occurrence.OccurredAt < cursor.Time
                || x.Occurrence.OccurredAt == cursor.Time && x.Id < cursor.Id);
        }
        var desc = request.SortDir switch { "desc" => true, "asc" => false, _ => throw new InvalidOperationException("El sentido de ordenamiento no es válido.") };
        IOrderedQueryable<UserNotification> ordered = incremental || request.SortBy == "date"
            ? (desc || incremental ? query.OrderByDescending(x => x.Occurrence.OccurredAt).ThenByDescending(x => x.Id) : query.OrderBy(x => x.Occurrence.OccurredAt).ThenBy(x => x.Id))
            : request.SortBy switch
            {
                "title" => desc ? query.OrderByDescending(SortableTitle).ThenByDescending(x => x.Id) : query.OrderBy(SortableTitle).ThenBy(x => x.Id),
                "severity" => desc ? query.OrderByDescending(x => x.Occurrence.Severity).ThenByDescending(x => x.Id) : query.OrderBy(x => x.Occurrence.Severity).ThenBy(x => x.Id),
                _ => throw new InvalidOperationException("La columna de ordenamiento no es válida.")
            };
        var page = incremental ? 1 : request.Page;
        var rows = await ordered.AsNoTracking().Skip((page - 1) * request.PageSize).Take(request.PageSize + 1).ToListAsync(ct);
        var hasMore = rows.Count > request.PageSize;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var next = incremental && hasMore && rows.Count > 0 ? EncodeCursor(rows[^1]) : null;
        var rowIds = rows.Select(row => row.Id).ToArray();
        var actionableIds = request.RequiresAction
            ? rowIds.ToHashSet()
            : (await ActionableNotificationIdsAsync(
                db.UserNotifications.Include(x => x.Occurrence).Where(x => rowIds.Contains(x.Id)),
                userId,
                ct)).ToHashSet();
        return new(await MapEventsAsync(rows, userId, actionableIds, ct), total, page, request.PageSize, next);
    }

    public async Task<NotificationSummaryDto> SummaryAsync(CancellationToken ct)
    {
        var userId = await UserIdAsync(ct);
        var query = await AuthorizedAsync(userId, ct);
        var counts = await query.GroupBy(_ => 1).Select(group => new
        {
            Total = group.Count(),
            Inbox = group.Count(x => !x.IsArchived),
            Archived = group.Count(x => x.IsArchived),
            Unread = group.Count(x => !x.IsArchived && !x.IsRead)
        }).SingleOrDefaultAsync(ct);
        var actionableIds = (await ActionableNotificationIdsAsync(query.Where(x => !x.IsArchived), userId, ct)).ToHashSet();
        var recent = await query.AsNoTracking().OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(25).ToListAsync(ct);
        return new(counts?.Total ?? 0, counts?.Inbox ?? 0, counts?.Archived ?? 0, counts?.Unread ?? 0, actionableIds.Count,
            await MapEventsAsync(recent, userId, actionableIds, ct), DateTimeOffset.UtcNow);
    }

    public async Task<NotificationDetailDto?> DetailAsync(Guid id, CancellationToken ct)
    {
        var row = await (await AuthorizedAsync(await UserIdAsync(ct), ct)).AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
        if (row is null) return null;
        var detail = await ReadDetailAsync(row, ct);
        var presentations = await NotificationProcessPresentationQuery.ReadAsync(db, [row.Occurrence],
            new Dictionary<Guid, NotificationEventStateDto> { [row.Occurrence.PublicId] = detail.Notification.State! }, ct);
        var presentation = presentations.GetValueOrDefault(row.Occurrence.PublicId);
        return detail with
        {
            Notification = NotificationProcessPresentationQuery.Apply(detail.Notification, presentation),
            ProcessDetails = presentation?.Details,
            ResultResolutions = presentation?.Resolutions ?? []
        };
    }

    public async Task<Guid?> ResolveOccurrenceAsync(Guid occurrenceId, CancellationToken ct)
        => await (await AuthorizedAsync(await UserIdAsync(ct), ct)).AsNoTracking()
            .Where(x => x.Occurrence.PublicId == occurrenceId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);

    private async Task<NotificationDetailDto> ReadDetailAsync(UserNotification row, CancellationToken ct)
    {
        var related = await RelatedAsync(row, ct);
        var resultMetrics = NotificationResultMetricsStorage.Read(row.Occurrence.ContextJson);
        var roles = await new NotificationAccessPolicy(db, current).RolesAsync(row.RecipientSysUserId, ct);
        if (OrganizationalNoticeMetadata.IsOrganizational(row.Occurrence))
            return (await OrganizationalNoticeDetailAsync(row, roles, ct)) with { RelatedNotifications = related, ResultMetrics = resultMetrics };
        if (CatalogModelNotice.IsCatalog(row.Occurrence) || CatalogControlNotice.IsRequestControl(row.Occurrence) || CatalogRequestAttentionNotice.IsNotice(row.Occurrence) || CatalogRequestAttentionNotice.IsFinal(row.Occurrence)
            || IndependentProcessNotice.IsNotice(row.Occurrence) && !NotificationAccessPolicy.CanView(roles, row.Occurrence.PermissionModule))
        {
            var catalogSource = row.Occurrence;
            var catalogStates = await NotificationEventStateQuery.ReadAsync(db, [catalogSource], ct);
            var catalogSummary = CatalogModelNotice.Summary(catalogSource);
            var catalogResources = await new NotificationResourceLinkQuery(db, roles, row.RecipientSysUserId).ReadAsync(catalogSource, ct);
            catalogSummary = catalogSummary with { PrimaryResource = catalogResources.FirstOrDefault(link => link.Id == catalogSource.ResourceId) };
            var actionable = LogicalAccountRequirementNotice.IsNotice(catalogSource)
                && (await ActionableNotificationIdsAsync(db.UserNotifications.Where(x => x.Id == row.Id), row.RecipientSysUserId, ct)).Length > 0;
            var catalogNotice = Map(row, catalogSummary, actionable) with { State = catalogStates[catalogSource.PublicId] };
            var canConsult = NotificationAccessPolicy.CanView(roles, "access-change-tasks");
            var localStatus = canConsult && (CatalogModelNotice.IsCatalog(catalogSource)
                    || catalogSource.ResourceType == nameof(ModelChangeRequest))
                ? await db.ModelChangeRequests.AsNoTracking().Where(x => x.PublicId == catalogSource.SourceId)
                    .Select(x => x.Status).SingleOrDefaultAsync(ct) : null;
            var catalogTask = !IndependentProcessNotice.IsNotice(catalogSource) && canConsult && catalogSource.ExecutionId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(item => item.PublicId == catalogSource.ExecutionId.Value, ct) : null;
            var catalogContext = catalogTask is not null
                ? NotificationEventSummaryQuery.EnrichContext(await NotificationContextQuery.ForExecutionAsync(
                    db, catalogTask, catalogSource.Reference, ct, includeTaskActors: true), catalogSummary)
                    with { EventSummary = catalogSource.Summary } : await NotificationCatalogContext.ReadAppliedAsync(db, catalogSource, ct) is { } capturedContext
                        ? NotificationEventSummaryQuery.EnrichContext(capturedContext, catalogSummary) with { EventSummary = catalogSource.Summary } : null;
            // La copia personal sobrevive al retiro del permiso. Sin consulta de la ficha,
            // el aviso de seguridad sólo identifica el recurso y su estado, incluso en copias anteriores.
            if (!canConsult && catalogContext is { IsPublicEventSnapshot: true }
                && catalogSource.ResourceType is nameof(SysGroup) or nameof(SysRole) or nameof(SysUser))
                catalogContext = catalogContext with
                {
                    Changes = catalogContext.Changes.Where(change => change.Field is "Nombre" or "Estado").ToArray()
                };
            var canOpenResource = LogicalAccountRequirementNotice.IsNotice(catalogSource)
                && NotificationAccessPolicy.CanView(roles, "access-deviations")
                && await db.AccessDeviations.AnyAsync(x => x.PublicId == catalogSource.ResourceId && !x.IsDeleted, ct)
                || ConnectorProcessNotice.IsNotice(catalogSource) && NotificationAccessPolicy.CanView(roles, "connectors")
                && await db.Connectors.AnyAsync(x => x.PublicId == catalogSource.ResourceId && !x.IsDeleted, ct);
            if (RegisteredRunNotice.IsNotice(catalogSource))
            {
                var kind = catalogSource.ResourceType == nameof(ReportRun) ? "reportRun" : "certificationRun";
                canOpenResource = catalogResources.Any(x => x.Kind == kind && x.Id == catalogSource.ResourceId);
            }
            return new NotificationDetailDto(catalogNotice, localStatus ?? catalogTask?.Status, [], catalogContext, catalogSource.Reference, catalogResources)
            {
                RelatedNotifications = related,
                ResultMetrics = resultMetrics,
                CanOpenOrigin = LogicalAccountRequirementNotice.IsNotice(catalogSource) || ConnectorProcessNotice.IsNotice(catalogSource) || RegisteredRunNotice.IsNotice(catalogSource)
                    ? canOpenResource : localStatus is not null || catalogTask is { IsDeleted: false }
            };
        }
        var eventQuery = new NotificationEventSummaryQuery(db, roles);
        var eventSummaries = await eventQuery.ReadAsync([row.Occurrence], ct);
        var states = await NotificationEventStateQuery.ReadAsync(db, [row.Occurrence], ct);
        var notice = Map(row, eventSummaries.GetValueOrDefault(row.Occurrence.PublicId)) with { State = states[row.Occurrence.PublicId] };
        string? status = null;
        byte[]? accessTaskVersion = null;
        var deleted = false;
        var source = row.Occurrence;
        if (source.SourceType is "Execution" or "Model")
        {
            var item = await db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == source.SourceId).Select(x => new { x.Status, x.IsDeleted }).SingleOrDefaultAsync(ct);
            deleted = item is null || item.IsDeleted;
            status = item?.Status;
        }
        else if (source.SourceType == ModelChangeApprovalGate.RequestSource)
        {
            status = await db.ModelChangeRequests.AsNoTracking().Where(x => x.PublicId == source.SourceId)
                .Select(x => x.Status).SingleOrDefaultAsync(ct);
            deleted = status is null;
        }
        else if (source.SourceType == "Access")
        {
            var task = await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().Where(x => x.PublicId == source.SourceId)
                .Select(x => new { x.Status, x.IsDeleted, x.RowVersion }).SingleOrDefaultAsync(ct);
            deleted = task is null || task.IsDeleted;
            status = task?.Status;
            accessTaskVersion = task?.RowVersion;
        }
        if (source.ResourceId.HasValue)
        {
            var resourceId = source.ResourceId.Value;
            deleted |= source.ResourceType switch
            {
                nameof(Connector) => !await db.Connectors.AsNoTracking().AnyAsync(x => x.PublicId == resourceId, ct),
                nameof(CertificationCampaign) => !await db.CertificationCampaigns.AsNoTracking().AnyAsync(x => x.PublicId == resourceId, ct),
                nameof(ReportDefinition) => !await db.ReportDefinitions.AsNoTracking().AnyAsync(x => x.PublicId == resourceId, ct),
                nameof(CertificationCampaignRun) => !await db.CertificationCampaignRuns.AsNoTracking().AnyAsync(x => x.PublicId == resourceId && !x.CertificationCampaign!.IsDeleted, ct),
                nameof(ConnectorRun) => !await db.ConnectorRuns.AsNoTracking().AnyAsync(x => x.PublicId == resourceId && !x.Connector!.IsDeleted, ct),
                nameof(ReportRun) => !await db.ReportRuns.AsNoTracking().AnyAsync(x => x.PublicId == resourceId, ct),
                _ => false
            };
        }
        ApprovalFlowDto? approvalFlow = null;
        var steps = new List<ApprovalStepDto>();
        var canDecide = false;
        if (source.ApprovalWorkflowId.HasValue)
        {
            var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.ApprovalWorkflowId, ct);
            if (workflow is not null)
            {
                deleted |= !await NotificationResourceState.ExistsAsync(db, workflow.ResourceType, workflow.ResourceInternalId, workflow.ResourceId, ct);
                approvalFlow = await ApprovalFlowQuery.ReadAsync(db, workflow, row.RecipientSysUserId, ct);
                steps.AddRange(approvalFlow.Steps);
                status = approvalFlow.Status;
                var isCurrentNotice = workflow.CurrentLevel == source.ApprovalLevel && source.Kind == "ApprovalPending";
                canDecide = !deleted && isCurrentNotice && notice.State?.Code == "Pending" && approvalFlow.CanApprove;
                approvalFlow = approvalFlow with { CanApprove = canDecide, CanReject = canDecide,
                    DecisionBlockReason = deleted ? "El recurso de la solicitud ya no está disponible."
                        : !isCurrentNotice && approvalFlow.CanApprove ? "Este aviso corresponde a otro nivel o a una decisión histórica."
                        : approvalFlow.DecisionBlockReason };
            }
        }
        var canRegisterReason = !deleted && accessTaskVersion is { Length: > 0 }
            && source.Kind == AccessRemediationReasonPending.NotificationKind
            && notice.State?.Code == "Pending" && (await ActionableNotificationIdsAsync(
                db.UserNotifications.Where(x => x.Id == row.Id), row.RecipientSysUserId, ct)).Length != 0;
        notice = notice with { ResourceDeleted = deleted, CanApprove = canDecide, CanReject = canDecide,
            RequiresAction = canDecide || canRegisterReason };
        var context = await NotificationContextQuery.ForOccurrenceAsync(db, source, ct, includeTaskActors: true);
        if (context is not null && notice.Event is { } eventSummary)
            context = NotificationEventSummaryQuery.EnrichContext(context, eventSummary);
        if (context is not null && source.Kind == "ProcessResult")
            notice = notice with { Title = NotificationContextQuery.ProcessResultTitle(notice.Title, NotificationContextQuery.ResultTitleLabel(context)) };
        var businessReference = Guid.TryParse(source.Reference, out _) ? context?.Resource ?? "" : source.Reference;
        if (source.SourceType is ("Model" or ModelChangeApprovalGate.RequestSource) && !string.IsNullOrWhiteSpace(context?.Resource)) businessReference = "";
        var resources = await new NotificationResourceLinkQuery(db, roles, row.RecipientSysUserId).ReadAsync(source, ct);
        if (notice.Event?.PrimaryResource is { } primary && !resources.Any(x => x.Kind == primary.Kind && x.Id == primary.Id))
            resources = new[] { primary }.Concat(resources).ToArray();
        return new(notice, deleted ? "Deleted" : status, steps, context, businessReference, resources)
        {
            RelatedNotifications = related,
            ResultMetrics = resultMetrics,
            ApprovalFlow = approvalFlow,
            CanOpenOrigin = source.SourceType is not ("Model" or ModelChangeApprovalGate.RequestSource or "Access")
                || NotificationAccessPolicy.CanView(roles, SysMenuPermissionsDocument.ChangeTasks),
            AccessReasonTaskRowVersion = canRegisterReason ? Convert.ToBase64String(accessTaskVersion!) : null
        };
    }

    public async Task<UserNotificationDto?> SetStateAsync(Guid id, bool value, bool archive, CancellationToken ct)
    {
        var row = await (await AuthorizedAsync(await UserIdAsync(ct), ct)).SingleOrDefaultAsync(x => x.PublicId == id, ct);
        if (row is null) return null;
        SetState(row, value, archive);
        await db.SaveChangesAsync(ct);
        return (await MapEventsAsync([row], row.RecipientSysUserId, null, ct))[0];
    }

    private static bool SetState(UserNotification row, bool value, bool archive)
    {
        if (archive)
        {
            if (row.IsArchived == value) return false;
            row.IsArchived = value;
        }
        else
        {
            if (row.IsRead == value) return false;
            row.IsRead = value;
            row.ReadAt = value ? DateTimeOffset.UtcNow : null;
        }
        return true;
    }

    private async Task<UserNotificationDto[]> MapEventsAsync(IReadOnlyCollection<UserNotification> rows, long userId,
        IReadOnlySet<long>? actionableIds, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var roles = await new NotificationAccessPolicy(db, current).RolesAsync(userId, ct);
        var events = await new NotificationEventSummaryQuery(db, roles).ReadAsync(
            rows.Select(x => x.Occurrence).DistinctBy(x => x.PublicId).ToArray(), ct);
        var states = await NotificationEventStateQuery.ReadAsync(db, rows.Select(x => x.Occurrence).DistinctBy(x => x.PublicId).ToArray(), ct);
        var presentations = await NotificationProcessPresentationQuery.ReadAsync(db,
            rows.Select(row => row.Occurrence).DistinctBy(notice => notice.PublicId).ToArray(), states, ct);
        return rows.Select(row => NotificationProcessPresentationQuery.Apply(Map(row, events.GetValueOrDefault(row.Occurrence.PublicId),
            actionableIds?.Contains(row.Id) ?? false) with
        {
            State = states[row.Occurrence.PublicId]
        }, presentations.GetValueOrDefault(row.Occurrence.PublicId))).ToArray();
    }

    private static UserNotificationDto Map(UserNotification row, NotificationEventSummaryDto? summary, bool requiresAction = false) => new(
        row.PublicId, row.Occurrence.Kind, NotificationTitle(row.Occurrence, summary),
        row.Occurrence.Summary, row.Occurrence.Severity,
        row.Occurrence.OccurredAt, row.CreatedAt, row.IsRead, row.ReadAt, row.IsArchived,
        row.Occurrence.Reference, row.Occurrence.SourceType == ModelChangeApprovalGate.RequestSource ? "Model" : row.Occurrence.SourceType,
        row.Occurrence.SourceId,
        row.Occurrence.ResourceType, row.Occurrence.ResourceId, Convert.ToBase64String(row.RowVersion),
        CanApprove: requiresAction && row.Occurrence.Kind == "ApprovalPending",
        CanReject: requiresAction && row.Occurrence.Kind == "ApprovalPending", RequiresAction: requiresAction,
        ApprovalWorkflowId: row.Occurrence.ApprovalWorkflowId, ApprovalLevel: row.Occurrence.ApprovalLevel, ReceiptReason: row.ReceiptReason)
        {
            Event = summary,
            EventDateLabel = NotificationEventDateLabel.For(row.Occurrence),
            SummaryEmphasis = NotificationSummaryEmphasis(row.Occurrence)
        };

    private static IReadOnlyList<string> NotificationSummaryEmphasis(NotificationOccurrence occurrence)
    {
        if (occurrence.SourceType != "LogicalAccountRequirement" || string.IsNullOrWhiteSpace(occurrence.ContextJson)) return [];
        try
        {
            using var document = JsonDocument.Parse(occurrence.ContextJson);
            if (!document.RootElement.TryGetProperty("summaryEmphasis", out var values)
                || values.ValueKind != JsonValueKind.Array) return [];
            return values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String)
                .Select(value => value.GetString()?.Trim()).Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string NotificationTitle(NotificationOccurrence source, NotificationEventSummaryDto? summary)
    {
        var title = NotificationContextQuery.CanonicalTitle(source.Kind, source.Title);
        if (source.Kind == OrganizationalNoticeContext.Kind && (source.Title is "Traslado efectivo" or "Retorno efectivo")
            && !string.IsNullOrWhiteSpace(source.Reference))
            title += ": " + source.Reference;
        return source.Kind == "ProcessResult" ? NotificationContextQuery.ProcessResultTitle(title, summary?.Operation) : title;
    }

    private static string EncodeCursor(UserNotification row) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{row.Occurrence.OccurredAt.UtcTicks}:{row.Id}"));
    private static (DateTimeOffset Time, long Id) DecodeCursor(string value)
    {
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(value)).Split(':');
            if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) throw new FormatException();
            return (new DateTimeOffset(ticks, TimeSpan.Zero), id);
        }
        catch (Exception error) when (error is FormatException or ArgumentOutOfRangeException)
        { throw new InvalidOperationException("El cursor de notificaciones no es válido."); }
    }
}
