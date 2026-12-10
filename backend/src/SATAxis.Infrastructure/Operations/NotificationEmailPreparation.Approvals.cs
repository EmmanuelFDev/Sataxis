using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class NotificationEmailPreparation
{
    private static string ApprovalScope(ApprovalWorkflow workflow)
        => $"approval:{workflow.SourceType}:{workflow.SourceId:D}:{workflow.ReportCycleId:D}";

    internal static async Task PrepareApprovalChangesAsync(SataxisDbContext db, CancellationToken ct)
    {
        if (NotificationPublicationScope.IsSuppressed) return;
        var changes = db.ChangeTracker.Entries<ApprovalWorkflow>()
            .Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray();
        foreach (var entry in changes.Where(x => x.State == EntityState.Modified && x.Entity.IsCurrent))
        {
            var workflow = entry.Entity;
            var previousLevel = entry.Property(x => x.CurrentLevel).OriginalValue;
            var previousStatus = entry.Property(x => x.Status).OriginalValue;
            if (previousStatus != "Pending" || previousLevel < 1 || previousLevel > workflow.Levels.Count) continue;
            if (workflow.CurrentLevel <= previousLevel && workflow.Status != "Approved") continue;
            var occurrence = new NotificationOccurrence
            {
                SourceType = workflow.SourceType, SourceId = workflow.SourceId, Reference = workflow.Title,
                ResourceType = workflow.ResourceType, ResourceId = workflow.ResourceId,
                ApprovalWorkflowId = workflow.PublicId, ApprovalLevel = previousLevel,
                OccurredAt = workflow.ResolvedAt ?? DateTimeOffset.UtcNow
            };
            var context = await WorkflowContextAsync(db, workflow, occurrence, ct);
            var pendingEventKey = $"approval:{workflow.PublicId:D}:level:{previousLevel}";
            var pendingEventId = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == pendingEventKey)?.PublicId
                ?? await db.NotificationOccurrences.Where(x => x.EventKey == pendingEventKey).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
            context = context with { OccurrenceId = pendingEventId };
            var decisions = await db.ApprovalWorkflowDecisions.AsNoTracking()
                .Where(x => x.ApprovalWorkflowId == workflow.Id && x.Level == previousLevel && x.Decision == "Approved").ToListAsync(ct);
            decisions.AddRange(db.ApprovalWorkflowDecisions.Local.Where(x => x.ApprovalWorkflowId == workflow.Id
                && x.Level == previousLevel && x.Decision == "Approved" && decisions.All(row => row.PublicId != x.PublicId)));
            var recipients = await LevelRecipientsAsync(db, workflow, previousLevel, decisions.Select(x => x.SysUserId), ct);
            var level = workflow.Levels[previousLevel - 1];
            var values = new Dictionary<string, string>(context.Variables, StringComparer.OrdinalIgnoreCase)
            {
                ["level"] = previousLevel.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["decisionMode"] = level.DecisionMode == ApprovalDecisionModes.Any ? "Uno" : "Todos",
                ["currentLevel"] = workflow.Status == "Pending" ? workflow.CurrentLevel.ToString(System.Globalization.CultureInfo.InvariantCulture) : "Sin niveles pendientes en este flujo",
                ["approvedBy"] = string.Join(", ", decisions.DistinctBy(x => x.PublicId)
                    .Select(x => string.IsNullOrWhiteSpace(x.UserDisplayName) ? x.Username : x.Username + " · " + x.UserDisplayName)),
                ["message"] = $"Se completó el nivel {previousLevel} de aprobación.\n\n"
                    + (decisions.Count > 0 ? "Aprobaciones registradas: " + string.Join(", ", decisions.DistinctBy(x => x.PublicId)
                        .Select(x => string.IsNullOrWhiteSpace(x.UserDisplayName) ? x.Username : x.Username + " · " + x.UserDisplayName)) + ".\n\n" : "")
                    + (workflow.Status == "Approved" ? "Este flujo completó sus niveles; la aprobación global de la solicitud y su ejecución conservan sus propias condiciones."
                        : $"La solicitud continúa con el nivel {workflow.CurrentLevel}.")
            };
            context = context with
            {
                EventKey = $"level-completed:{workflow.PublicId:D}:{workflow.ReportCycleId:D}:{previousLevel}",
                Level = previousLevel, Variables = values
            };
            context = context with { DetailPath = DetailPath(context) };
            foreach (var recipient in recipients)
                await StageAsync(db, EmailNotificationTypes.ApprovalLevelCompleted, ApprovalScope(workflow), context,
                    recipient with { Reason = $"Aprobador del nivel {previousLevel}" }, ct);
        }

        var sources = changes.Select(x => (x.Entity.SourceType, x.Entity.SourceId)).ToHashSet();
        foreach (var entry in db.ChangeTracker.Entries<ModelChangeRequest>().Where(x => x.State == EntityState.Modified
                     && x.Property(row => row.Status).IsModified))
            if (entry.Entity.Status is ModelChangeRequestStatuses.Withdrawn or ModelChangeRequestStatuses.Rejected
                || entry.Entity.Status == ModelChangeRequestStatuses.Accepted && entry.Entity.ApprovedAt.HasValue)
                sources.Add((ModelChangeApprovalGate.RequestSource, entry.Entity.PublicId));
        foreach (var entry in db.ChangeTracker.Entries<ExecutionQueueItem>().Where(x => x.State == EntityState.Modified
                     && x.Entity.JobType != ExecutionQueueTypes.Notification
                     && (x.Property(row => row.Status).IsModified || x.Property(row => row.ResultJson).IsModified)))
        {
            var before = ReadApproved(entry.Property(x => x.ResultJson).OriginalValue);
            if ((!before && ReadApproved(entry.Entity.ResultJson))
                || entry.Property(x => x.Status).IsModified && entry.Entity.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
                sources.Add(("Model", entry.Entity.PublicId));
        }
        foreach (var entry in db.ChangeTracker.Entries<AccessRemediationTask>().Where(x => x.State == EntityState.Modified
                     && x.Property(row => row.Status).IsModified
                     && x.Entity.Status is AccessRemediationStatuses.Approved or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Cancelled))
            sources.Add(("Access", entry.Entity.PublicId));
        foreach (var source in sources)
            await PrepareRequestOutcomeAsync(db, source.SourceType, source.SourceId, ct);
    }

    private static bool ReadApproved(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("approved", out var approved) && approved.ValueKind == JsonValueKind.True;
    }

    private static async Task<IReadOnlyList<EmailRecipient>> LevelRecipientsAsync(SataxisDbContext db,
        ApprovalWorkflow workflow, int number, IEnumerable<long> voters, CancellationToken ct)
    {
        var level = workflow.Levels[number - 1];
        var obligations = workflow.Resolution?.Obligations.Where(x => x.Level == number).ToArray();
        var users = obligations is null ? new[] { level.UserId }.OfType<Guid>().ToArray()
            : obligations.Select(x => x.UserId).OfType<Guid>().Distinct().ToArray();
        var groups = obligations is null ? new[] { level.GroupId }.OfType<Guid>().ToArray()
            : obligations.Select(x => x.GroupId).OfType<Guid>().Distinct().ToArray();
        var userIds = await db.SysUsers.Where(x => users.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(ct);
        userIds.AddRange(await (from membership in db.SysUserGroups
                               join groupRow in db.SysGroups on membership.SysGroupId equals groupRow.Id
                               where groups.Contains(groupRow.PublicId) && groupRow.IsActive
                               select membership.SysUserId).ToListAsync(ct));
        var eligible = new List<long>();
        foreach (var id in userIds.Distinct())
        {
            var actor = db.SysUsers.Local.FirstOrDefault(x => x.Id == id) ?? await db.SysUsers.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (actor is null || !actor.IsActive || actor.IsDeleted || db.Entry(actor).State == EntityState.Deleted
                || !workflow.AllowRequesterSelfApproval && workflow.RequesterSysUserId == id
                || !await ApprovalWorkflowCapacity.HasActiveIdentityAsync(db, actor.PersonId, ct)) continue;
            eligible.Add(id);
        }
        // Los votos válidos ya emitidos siguen formando parte del cierre, aunque cambió una designación.
        eligible.AddRange(voters);
        return await RecipientsAsync(db, eligible, [], $"Aprobador del nivel {number}", ct);
    }

    private static async Task<EmailDeliveryContext> WorkflowContextAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        NotificationOccurrence occurrence, CancellationToken ct)
    {
        var details = await NotificationContextQuery.ForOccurrenceAsync(db, occurrence, ct);
        var values = new Dictionary<string, string>
        {
            ["resource"] = details?.Resource ?? workflow.Title, ["operation"] = details?.Operation ?? "Realizar cambio",
            ["requester"] = details?.RequestedBy ?? "", ["operationReason"] = details?.RequestReason ?? "",
            ["changes"] = DescribeChanges(details)
        };
        var reference = details is not null && !string.IsNullOrWhiteSpace(details.Resource)
            ? string.IsNullOrWhiteSpace(details.Operation) ? details.Resource : details.Operation + " · " + details.Resource
            : occurrence.Reference;
        var context = Context(occurrence, occurrence.EventKey, values) with { CycleId = workflow.ReportCycleId, Reference = reference };
        return context with { DetailPath = DetailPath(context) };
    }

    internal static async Task PrepareRequestOutcomeAsync(SataxisDbContext db, string sourceType, Guid sourceId, CancellationToken ct)
    {
        var workflows = await db.ApprovalWorkflows.Where(x => x.IsCurrent && x.SourceType == sourceType && x.SourceId == sourceId).ToListAsync(ct);
        foreach (var local in db.ApprovalWorkflows.Local.Where(x => x.IsCurrent && x.SourceType == sourceType && x.SourceId == sourceId))
        {
            workflows.RemoveAll(x => x.PublicId == local.PublicId);
            workflows.Add(local);
        }
        if (workflows.Count == 0)
        {
            // Cancelar una solicitud sin aprobaciones también cierra una operación de negocio.
            // No crear flujos persistidos ni convertir los hijos de un lote en solicitudes nuevas.
            var cancelled = await CancelledWithoutWorkflowAsync(db, sourceType, sourceId, ct);
            if (cancelled is null) return;
            workflows.Add(cancelled);
        }
        if (workflows.Select(x => x.ReportCycleId).Distinct().Count() != 1) return;
        string? type = null;
        DateTimeOffset? at = null;
        var reason = "";
        if (sourceType == ModelChangeApprovalGate.RequestSource)
        {
            var request = db.ModelChangeRequests.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.ModelChangeRequests.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (request is null) return;
            if (request.Status == ModelChangeRequestStatuses.Withdrawn)
                type = EmailNotificationTypes.RequestCancelled;
            else if (request.Status == ModelChangeRequestStatuses.Rejected)
                type = EmailNotificationTypes.RequestRejected;
            else if (request.ApprovedAt.HasValue && workflows.All(x => x.Status == "Approved"))
            {
                type = EmailNotificationTypes.RequestApproved;
                at = request.ApprovedAt;
            }
        }
        else if (sourceType == "Model")
        {
            var root = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (root is null) return;
            if (root.Status == ExecutionQueueStatuses.Cancelled && root.FinishedAt.HasValue)
            {
                var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, root, [], ct);
                if (scope.Pending) return;
                type = EmailNotificationTypes.RequestCancelled; at = root.FinishedAt; reason = root.CancelReason;
            }
            else if (root.Status == ExecutionQueueStatuses.Rejected)
            {
                type = EmailNotificationTypes.RequestRejected; at = root.FinishedAt;
            }
            else if (ReadApproved(root.ResultJson) && workflows.All(x => x.Status == "Approved"))
                type = EmailNotificationTypes.RequestApproved;
        }
        else if (sourceType == "Access")
        {
            var task = db.AccessRemediationTasks.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (task is null) return;
            if (task.Status == AccessRemediationStatuses.Cancelled)
            {
                type = EmailNotificationTypes.RequestCancelled; at = workflows.Max(x => x.ResolvedAt); reason = task.Comment;
            }
            else if (task.Status == AccessRemediationStatuses.Rejected)
            {
                type = EmailNotificationTypes.RequestRejected; at = workflows.Max(x => x.ResolvedAt); reason = task.Comment;
            }
            else if (workflows.All(x => x.Status == "Approved") && task.Status is not (AccessRemediationStatuses.Created or AccessRemediationStatuses.PendingApproval))
                type = EmailNotificationTypes.RequestApproved;
        }
        if (type is null) return;
        var workflow = workflows.OrderByDescending(x => x.ResolvedAt).ThenByDescending(x => x.Id).First();
        var scopeKey = ApprovalScope(workflow);
        if (db.Database.IsSqlServer() && db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.EmailOutcome:" + scopeKey, ct);
        if (type == EmailNotificationTypes.RequestRejected)
        {
            var workflowIds = workflows.Select(x => x.Id).ToArray();
            var rejection = await db.ApprovalWorkflowDecisions.AsNoTracking()
                .Where(x => workflowIds.Contains(x.ApprovalWorkflowId) && x.Decision == "Rejected")
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            rejection ??= db.ApprovalWorkflowDecisions.Local.LastOrDefault(x => workflows.Any(row => row.Id == x.ApprovalWorkflowId) && x.Decision == "Rejected");
            if (rejection is not null) { reason = rejection.Comment; at = rejection.DecidedAt; }
        }
        var occurrence = new NotificationOccurrence
        {
            SourceType = sourceType, SourceId = sourceId, ResourceType = workflow.ResourceType, ResourceId = workflow.ResourceId,
            Reference = workflow.Title, ApprovalWorkflowId = workflow.PublicId == Guid.Empty ? null : workflow.PublicId,
            OccurredAt = at ?? workflow.ResolvedAt ?? DateTimeOffset.UtcNow
        };
        var context = await WorkflowContextAsync(db, workflow, occurrence, ct);
        var outcomeEventKey = type is EmailNotificationTypes.RequestApproved or EmailNotificationTypes.RequestRejected
            ? $"approval:{workflow.PublicId:D}:{workflow.Status}" : null;
        var outcomeEventId = outcomeEventKey is null ? null
            : db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == outcomeEventKey)?.PublicId
                ?? await db.NotificationOccurrences.Where(x => x.EventKey == outcomeEventKey).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
        if (outcomeEventId is null && type == EmailNotificationTypes.RequestCancelled && at.HasValue)
            outcomeEventId = db.NotificationOccurrences.Local.Where(x => x.SourceId == sourceId && x.Kind == "ProcessResult" && x.OccurredAt >= at.Value)
                .OrderByDescending(x => x.OccurredAt).Select(x => (Guid?)x.PublicId).FirstOrDefault()
                ?? await db.NotificationOccurrences.Where(x => x.SourceId == sourceId && x.Kind == "ProcessResult" && x.OccurredAt >= at.Value)
                    .OrderByDescending(x => x.OccurredAt).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);
        context = context with { OccurrenceId = outcomeEventId };
        context = context with { DetailPath = DetailPath(context) };
        var values = new Dictionary<string, string>(context.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["decisionReason"] = reason,
            ["message"] = type == EmailNotificationTypes.RequestApproved
                ? "La solicitud obtuvo todas las aprobaciones requeridas.\n\nLa aprobación no acredita la ejecución del cambio ni de sus accesos."
                : type == EmailNotificationTypes.RequestRejected
                    ? "La solicitud fue rechazada.\n\nYa no admite aprobaciones pendientes."
                    : "La solicitud quedó cancelada.\n\nConsultá el resultado de su alcance y de cualquier limpieza necesaria. La cancelación no acredita una reversión física."
        };
        context = context with { EventKey = $"{scopeKey}:outcome:{type}", Variables = values };
        var recipients = (await RecipientsAsync(db, workflows.Select(x => x.RequesterSysUserId).OfType<long>(), [], "Solicitante", ct)).ToList();
        if (type != EmailNotificationTypes.RequestApproved)
        {
            var prior = await db.Notifications.IgnoreQueryFilters().Where(x => x.EmailScopeKey == scopeKey
                && x.EmailType == EmailNotificationTypes.ApprovalRequested && (x.Status == "Sent" || x.Status == "Sending" || x.MayHaveBeenDelivered)).ToListAsync(ct);
            prior.AddRange(db.Notifications.Local.Where(x => x.EmailScopeKey == scopeKey
                && x.EmailType == EmailNotificationTypes.ApprovalRequested && (x.Status == "Sent" || x.Status == "Sending" || x.MayHaveBeenDelivered)
                && prior.All(row => row.PublicId != x.PublicId)));
            recipients.AddRange(await RecipientsAsync(db, prior.Select(x => x.RecipientSysUserId).OfType<long>(),
                prior.Select(x => x.RecipientPersonId).OfType<long>(), "Aprobador avisado de la solicitud", ct));
        }
        foreach (var group in recipients.GroupBy(x => x.Key))
        {
            var recipient = group.First() with { Reason = string.Join("; ", group.Select(x => x.Reason).Distinct()) };
            if (type == EmailNotificationTypes.RequestApproved && await MergeFinalApprovalAsync(db, scopeKey, workflow, context, recipient, ct)) continue;
            await StageAsync(db, type, scopeKey, context, recipient, ct);
        }
    }

    private static async Task<ApprovalWorkflow?> CancelledWithoutWorkflowAsync(SataxisDbContext db, string sourceType, Guid sourceId, CancellationToken ct)
    {
        if (sourceType == ModelChangeApprovalGate.RequestSource)
        {
            var request = db.ModelChangeRequests.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.ModelChangeRequests.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (request?.Status != ModelChangeRequestStatuses.Withdrawn) return null;
            return new ApprovalWorkflow { PublicId = Guid.Empty, SourceType = sourceType, SourceId = sourceId,
                ReportCycleId = Guid.Empty, RequesterSysUserId = request.RequestedBySysUserId,
                Title = "Solicitud de cambio", ResolvedAt = DateTimeOffset.UtcNow };
        }
        if (sourceType == "Model")
        {
            var item = db.ExecutionQueueItems.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (item is null || item.ParentExecutionQueueItemId.HasValue || item.Status != ExecutionQueueStatuses.Cancelled
                || !item.RequestedBySysUserId.HasValue || item.JobType is not (ExecutionQueueTypes.LaborRoleAssignment
                    or ExecutionQueueTypes.LaborRoleRemoval or ExecutionQueueTypes.PositionModelApplication or ExecutionQueueTypes.RoleModelApplication
                    or ExecutionQueueTypes.LaborRoleModelApplication or ExecutionQueueTypes.PermissionModelApplication or ExecutionQueueTypes.AgileRoleModelApplication
                    or ExecutionQueueTypes.AgileStructureModelApplication or ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
                    or ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval or ExecutionQueueTypes.AgilePersonLifecycle
                    or ExecutionQueueTypes.AccessModelReconciliation or ExecutionQueueTypes.FormalOrganizationLifecycle
                    or ExecutionQueueTypes.TechnicalCatalogLifecycle or ExecutionQueueTypes.OperationalCatalogLifecycle
                    or ExecutionQueueTypes.OrganizationUnitPositionLifecycle)) return null;
            return new ApprovalWorkflow { PublicId = Guid.Empty, SourceType = sourceType, SourceId = sourceId, ReportCycleId = Guid.Empty,
                RequesterSysUserId = item.RequestedBySysUserId, Title = "Solicitud de cambio", ResolvedAt = item.FinishedAt };
        }
        if (sourceType == "Access")
        {
            var task = db.AccessRemediationTasks.Local.FirstOrDefault(x => x.PublicId == sourceId)
                ?? await db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.PublicId == sourceId, ct);
            if (task is null || task.Status != AccessRemediationStatuses.Cancelled || !task.CreatedBySysUserId.HasValue
                || task.CertificationCampaignId.HasValue || task.CertificationItemId.HasValue
                || await db.AccessRemediationTaskOrigins.AnyAsync(x => x.AccessRemediationTaskId == task.Id, ct)
                || db.AccessRemediationTaskOrigins.Local.Any(x => x.AccessRemediationTaskId == task.Id && !x.IsDeleted)) return null;
            return new ApprovalWorkflow { PublicId = Guid.Empty, SourceType = sourceType, SourceId = sourceId, ReportCycleId = task.NotificationCycleId,
                RequesterSysUserId = task.CreatedBySysUserId, Title = task.TaskNumber, ResolvedAt = task.UpdatedAt };
        }
        return null;
    }

    private static async Task<bool> MergeFinalApprovalAsync(SataxisDbContext db, string scopeKey, ApprovalWorkflow workflow,
        EmailDeliveryContext finalContext, EmailRecipient recipient, CancellationToken ct)
    {
        var rows = await db.Notifications.Where(x => x.EmailScopeKey == scopeKey && x.RecipientKey == recipient.Key
            && x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted).ToListAsync(ct);
        rows.AddRange(db.Notifications.Local.Where(x => x.EmailScopeKey == scopeKey && x.RecipientKey == recipient.Key
            && x.EmailType == EmailNotificationTypes.ApprovalLevelCompleted && rows.All(row => row.PublicId != x.PublicId)));
        if (rows.Any(x => ReadContext(x).IncludesRequestApproval)) return true;
        var closing = rows.SingleOrDefault(x => ReadContext(x).WorkflowId == workflow.PublicId
            && ReadContext(x).Level == workflow.CurrentLevel && x.Status == "Pending");
        if (closing is null) return false;
        var context = ReadContext(closing);
        var reason = context.ReceiptReason + "; Solicitante";
        var values = new Dictionary<string, string>(context.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["message"] = $"Se completó el nivel {context.Level}, del que sos aprobador.\n\n" + finalContext.Variables["message"]
        };
        context = context with { IncludesRequestApproval = true, ReceiptReason = reason, Variables = values };
        Compose(closing, context, recipient with { Reason = reason }, await ConfigurationAsync(db, ct));
        closing.DeliveryContextJson = JsonSerializer.Serialize(context, JsonOptions);
        return true;
    }

    internal static async Task PrepareCorrectiveAsync(SataxisDbContext db, Notification notification,
        EmailDeliveryContext context, CancellationToken ct)
    {
        if (notification.EmailType == EmailNotificationTypes.ApprovalRequested
            && (notification.Status == "Sent" || notification.MayHaveBeenDelivered))
            await PrepareRequestOutcomeAsync(db, context.SourceType, context.SourceId, ct);
    }
}
