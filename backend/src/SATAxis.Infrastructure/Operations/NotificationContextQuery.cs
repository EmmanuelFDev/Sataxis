using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Contexto funcional autorizado del origen. No publica payloads ni identificadores internos.</summary>
internal static class NotificationContextQuery
{
    internal static async Task<NotificationContextDto?> ForOccurrenceAsync(SataxisDbContext db, NotificationOccurrence source,
        CancellationToken ct, bool includeTaskActors = false)
    {
        if (source.SourceType == ModelChangeApprovalGate.RequestSource)
        {
            var request = db.ModelChangeRequests.Local.FirstOrDefault(x => x.PublicId == source.SourceId)
                ?? await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
                    .SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct);
            return request is null ? null : await NotificationCatalogContext.ForRequestAsync(db, request, ct);
        }
        if (source.SourceType is "Model" or "Execution")
        {
            var item = db.ExecutionQueueItems.Local.FirstOrDefault(value => value.PublicId == source.SourceId)
                ?? await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(value => value.PublicId == source.SourceId, ct);
            if (item is null) return null;
            var context = await ForExecutionAsync(db, item, source.Reference, ct, includeTaskActors);
            var sameResult = source.Kind == "ProcessResult" && item.FinishedAt == source.OccurredAt;
            var summary = IndependentProcessNotice.IsNotice(source) ? source.Summary
                : sameResult && item.Status == ExecutionQueueStatuses.Cancelled ? "El proceso fue cancelado."
                : sameResult && !string.IsNullOrWhiteSpace(context.EventSummary) ? context.EventSummary : EventSummary(source);
            if (TestDataQueueJobTypes.All.Contains(item.JobType) && !sameResult)
                context = context with { Resource = NotificationEventSummaryQuery.TestDataSetName(item, default) };
            return context with { EventSummary = summary };
        }
        if (source.SourceType == "Access")
        {
            var task = db.AccessRemediationTasks.Local.FirstOrDefault(value => value.PublicId == source.SourceId)
                ?? await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(value => value.PublicId == source.SourceId, ct);
            if (task is null) return null;
            var context = await ForAccessAsync(db, task, ct, includeTaskActors: includeTaskActors);
            var sameResult = source.Kind == "AccessVerificationResult" ? task.VerifiedAt == source.OccurredAt
                : source.Kind == "AccessExecutionResult" && task.ExecutedAt == source.OccurredAt && !task.VerifiedAt.HasValue;
            return context with { EventSummary = sameResult && !string.IsNullOrWhiteSpace(task.ResultSummary)
                ? task.ResultSummary : EventSummary(source) };
        }
        if (source.SourceType == "Connector")
        {
            var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(value => value.PublicId == source.SourceId, ct);
            return connector is null ? null : new("Sincronizar Conector", connector.Name, "", "", "", [], EventSummary(source));
        }
        return null;
    }

    internal static async Task<NotificationContextDto> ForExecutionAsync(SataxisDbContext db, ExecutionQueueItem item, string reference, CancellationToken ct,
        bool includeTaskActors = false)
    {
        var snapshot = item.Id <= 0 ? null : db.AccessChangeEntitySnapshots.Local.FirstOrDefault(value => value.ExecutionQueueItemId == item.Id)
            ?? await db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(value => value.ExecutionQueueItemId == item.Id, ct);
        var modelApproval = GovernedExecutionQueueJobTypes.Contains(item.JobType)
            || db.ApprovalWorkflows.Local.Any(x => x.SourceType == "Model" && x.SourceId == item.PublicId)
            || await db.ApprovalWorkflows.AsNoTracking().AnyAsync(x => x.SourceType == "Model" && x.SourceId == item.PublicId, ct);
        using var payload = Parse(item.PayloadJson);
        using var before = Parse(snapshot?.BeforeJson ?? Value(payload.RootElement, "beforeJson"));
        using var after = Parse(snapshot?.AfterJson ?? Value(payload.RootElement, "afterJson"));
        using var definition = Parse(Value(payload.RootElement, "modelDefinitionJson"));
        using var result = Parse(item.ResultJson);
        var isMovementTransition = ModelChangeReviewProjection.IsMovementTransition(item);
        var transition = await ModelChangeReviewProjection.ReadTransitionAsync(db, item, payload.RootElement, ct);
        var names = ChangeReferenceNames.Read(snapshot?.ChangeReferenceNamesJson ?? item.ChangeReferenceNamesJson);
        // Algunas bajas conservan la misma foto en la tarea para validar el estado de origen.
        // El checkpoint aplicado acredita que esa relación dejó de existir.
        var removalApplied = snapshot is { AppliedAt: not null } && item.EntityId == snapshot.EntityId
            && item.EntityType == snapshot.EntityType
            && string.Equals(snapshot.BeforeJson, snapshot.AfterJson, StringComparison.Ordinal)
            && (item.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && item.OperationType == ExecutionOperationTypes.Delete
                || item.JobType == ExecutionQueueTypes.LaborRoleRemoval && item.OperationType == ExecutionOperationTypes.RemoveRelation
                    && item.EntityType == nameof(PersonAdditionalLaborRoleAssignment));
        var changes = removalApplied
            ? NotificationCatalogChangeProjection.Compare(names,
                NotificationCatalogChangeProjection.Snapshot(before.RootElement, item.EntityType),
                NotificationCatalogChangeProjection.Snapshot(null, item.EntityType))
            : await ModelChangeReviewProjection.ReadExecutionAsync(db, item, before.RootElement, after.RootElement,
                Value(payload.RootElement, "operationVariant"), definition.RootElement, transition, names, ct);
        var beforeProfile = ModelChangeReviewProjection.Profile(before.RootElement, false);
        var afterProfile = ModelChangeReviewProjection.Profile(after.RootElement, true);
        var name = Value(beforeProfile, "Name");
        var code = Value(beforeProfile, "Code");
        if (name.Length == 0) name = Value(afterProfile, "Name");
        if (code.Length == 0) code = Value(afterProfile, "Code");
        var resource = name.Length > 0 && code.Length > 0 && name != code ? $"{name} ({code})" : name.Length > 0 ? name : code;
        if (item.EntityType is nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment)
            or nameof(PersonAgileRoleAssignment))
        {
            var profile = beforeProfile.ValueKind == JsonValueKind.Object && beforeProfile.EnumerateObject().Any() ? beforeProfile : afterProfile;
            var personId = transition?.PersonId;
            resource = (personId.HasValue ? names.Find<Person>(personId)?.Name
                : names.Name("personId", ModelChangeReviewProjection.Property(profile, "personId"))) ?? resource;
        }
        if (resource.Length == 0 && !GovernedExecutionQueueJobTypes.Contains(item.JobType) && !Guid.TryParse(reference, out _)) resource = reference;
        if (resource.Length == 0)
        {
            var resourceType = item.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal) ? item.EntityType.Split(':')[1] : item.EntityType;
            var captured = names.Find(resourceType, item.EntityId);
            if (captured is not null)
                resource = captured.Secondary.Length > 0 ? $"{captured.Name} · {captured.Secondary}" : captured.Name;
            else if (resourceType != nameof(ExecutionQueueItem) && ChangeReferenceNames.Target(resourceType, item.EntityId) is null
                && await NotificationResourceState.FindAsync(db, resourceType, item.EntityId, ct) is { } entity)
            {
                resource = ExecutionQueueWaitingResourceReferenceResolver.DisplayName(entity);
                if (resource == entity.GetType().Name) resource = "";
                var secondary = ExecutionQueueWaitingResourceReferenceResolver.SecondaryText(entity);
                if (secondary.Length > 0) resource += $" · {secondary}";
            }
        }
        if (resource.Length == 0 && !Guid.TryParse(reference, out _)) resource = reference;
        var operation = transition?.Operation ?? (isMovementTransition ? ModelChangeReviewProjection.MovementTransitionOperation
            : item.JobType == CertificationCampaignQueueJobTypes.RemediateRun ? "Remediar certificación en lote"
            : CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
            ? "Ejecutar certificación"
            : modelApproval
            ? AccessTaskOperationLabels.ModelFromPayload(item.JobType, item.OperationType, item.EntityType, item.PayloadJson)
            : NotificationEventSummaryQuery.ExecutionOperation(item));
        if (TestDataQueueJobTypes.All.Contains(item.JobType))
            resource = NotificationEventSummaryQuery.TestDataSetName(item, result.RootElement);
        if (changes.Count == 0 && modelApproval && !isMovementTransition && item.OperationType != ExecutionOperationTypes.Create)
            changes = [new("Cambio solicitado", snapshot is null && Value(payload.RootElement, "beforeJson").Length == 0
                ? "No se registró una fotografía anterior" : "Sin diferencias legibles en la fotografía conservada",
                operation + (resource.Length > 0 ? $" · {resource}" : ""))];
        var reasons = new[] { Value(payload.RootElement, "reason"), Value(payload.RootElement, "justification"),
            item.JobType == CertificationCampaignQueueJobTypes.RemediateRun ? Value(payload.RootElement, "operationReason") : "" };
        var observations = Value(payload.RootElement, "comment");
        var reasonContext = payload.RootElement.TryGetProperty("reasonContext", out var savedReasonContext)
            && savedReasonContext.ValueKind == JsonValueKind.Object
            ? OperationReasonContextStorage.Read(savedReasonContext.GetRawText()) : null;
        var reasonActors = await ReasonActorsAsync(db, reasonContext, ct);
        var requesterId = item.RequestedBySysUserId;
        if (!requesterId.HasValue && item.EntityType == nameof(AccessRemediationTask) && item.EntityId is > 0)
        {
            var accessTask = db.AccessRemediationTasks.Local.FirstOrDefault(value => value.Id == item.EntityId)
                ?? await db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(value => value.Id == item.EntityId, ct);
            if (accessTask is not null)
                requesterId = await AccessRemediationRequesterResolver.ForTaskAsync(db, accessTask, ct);
        }
        if (!requesterId.HasValue)
            requesterId = item.ParentExecutionQueueItemId.HasValue
                ? await AccessRemediationRequesterResolver.ForOriginAsync(db, item.Id > 0 ? item.Id : item.ParentExecutionQueueItemId.Value, ct)
                : item.CreatedBySysUserId;
        NotificationTaskActorsDto? taskActors = null;
        if (includeTaskActors)
        {
            taskActors = await TaskActorsAsync(db, requesterId, reasonContext, ct);
        }
        if (item.Status == ExecutionQueueStatuses.Cancelled && !string.IsNullOrWhiteSpace(item.CancelReason))
            observations = string.Join("\n", new[] { observations, $"Motivo de cancelación: {item.CancelReason}" }.Where(value => value.Length > 0));
        var resultSummary = Value(result.RootElement, "summary");
        return new(operation, resource, await RequesterAsync(db, requesterId, ct),
            string.Join("\n", reasons.Where(value => value.Length > 0).Distinct()), observations, changes,
            string.IsNullOrWhiteSpace(resultSummary) ? item.ProgressMessage : resultSummary)
        {
            OperationReasonAuthor = reasonActors.Author,
            OperationReasonInitiator = reasonActors.Initiator,
            TaskActors = taskActors,
            IsRequestedScope = item.OperationType == ExecutionOperationTypes.SynchronizeAccess
                && PropertyRequestedOperation(afterProfile),
            RequestedEffect = isMovementTransition
                ? transition is null
                    ? "No se conserva el vínculo verificable con el traslado de origen."
                    : "Se programó la reconciliación de accesos para esta transición de Unidad/Posición."
                : null,
            ChangePresentation = item.OperationType switch
            {
                ExecutionOperationTypes.Create => NotificationChangePresentations.Values,
                ExecutionOperationTypes.Delete => NotificationChangePresentations.Removal,
                _ => NotificationChangePresentations.Comparison
            }
        };
    }

    private static bool PropertyRequestedOperation(JsonElement profile)
        => ModelChangeReviewProjection.Property(profile, "requestedOperation") is { ValueKind: JsonValueKind.String } operation
            && operation.GetString() == "Sincronizar accesos";

    internal static async Task<NotificationContextDto> ForAccessAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct,
        IReadOnlyCollection<SysRole>? resourceRoles = null, bool includeTaskActors = false)
    {
        var labels = new List<string>();
        var resourceParts = new List<NotificationResourcePartDto>();
        var names = ChangeReferenceNames.Read(task.ChangeReferenceNamesJson);
        async Task AddResourceAsync<T>(string type, long? id) where T : PublicEntity
        {
            var reference = names.Find<T>(id);
            if (reference is null) return;
            var label = $"{type}: {reference.Name}";
            labels.Add(label);
            if (resourceRoles is null) return;
            var target = NotificationResourceLinkQuery.CatalogTarget(reference.EntityType);
            var link = target is not null && NotificationAccessPolicy.CanView(resourceRoles, target.Value.Module)
                && NotificationResourceState.CanNavigate(db, await db.Set<T>().AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == reference.InternalId && x.PublicId == reference.PublicId, ct))
                ? new NotificationResourceLinkDto(target.Value.Kind, reference.PublicId, label) : null;
            resourceParts.Add(new(type, reference.Name, link));
        }
        await AddResourceAsync<Person>("Identidad", task.PersonId);
        await AddResourceAsync<Account>("Cuenta", task.AccountId);
        await AddResourceAsync<TechnicalRole>("Rol Técnico", task.TechnicalRoleId);
        await AddResourceAsync<TechnicalPermission>("Permiso Técnico", task.TechnicalPermissionId);
        await AddResourceAsync<BusinessApplication>("Aplicación", task.BusinessApplicationId);
        await AddResourceAsync<Connector>("Conector", task.ConnectorId);
        if (labels.Count == 0 && !string.IsNullOrWhiteSpace(task.RecommendedAction)) labels.Add(task.RecommendedAction);
        var effect = AccessTaskOperationLabels.Access(task.RemediationType)
            + (labels.Count > 0 ? $": {string.Join(" · ", labels)}." : ".");
        var context = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
        if (!string.IsNullOrWhiteSpace(task.Justification) && (context is null || context.Origin == "Unknown"))
        {
            // Las tareas anteriores pueden conservar sólo el vínculo al trabajo individual.
            // Recuperar la procedencia únicamente si hay un origen inequívoco y el texto coincide.
            var origins = await db.Set<AccessRemediationTaskOrigin>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == task.Id)
                .Select(x => x.ExecutionQueueItemId).Distinct().Take(2).ToArrayAsync(ct);
            if (origins.Length == 1 && await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => x.Id == origins[0] && !x.IsDeleted, ct))
            {
                var recovered = await OperationReasonContextStorage.FromOriginAsync(db, origins[0], task.Justification,
                    task.RequiresJustification, ct);
                if (recovered?.Origin == "HumanReused") context = recovered;
            }
        }
        var reasonActors = await ReasonActorsAsync(db, context, ct);
        var taskActors = includeTaskActors
            ? await TaskActorsAsync(db, await AccessRemediationRequesterResolver.ForTaskAsync(db, task, ct), context, ct)
            : null;
        return new(AccessTaskOperationLabels.Access(task.RemediationType), string.Join(" · ", labels),
            await RequesterAsync(db, task.CreatedBySysUserId, ct), task.Justification, task.Comment,
            [new("Acceso solicitado", "Estado físico previo no confirmado al solicitar", effect)])
        {
            OperationReasonAuthor = reasonActors.Author,
            OperationReasonInitiator = reasonActors.Initiator,
            TaskActors = taskActors,
            RequestedEffect = "La tabla describe la operación solicitada. La ejecución y su verificación se informan por separado.",
            ResourceParts = resourceParts
        };
    }

    private static async Task<NotificationTaskActorsDto> TaskActorsAsync(SataxisDbContext db, long? requesterId,
        OperationReasonContext? context, CancellationToken ct)
    {
        var publicIds = new[] { context?.InitiatorUserId, context?.AuthorUserId }
            .OfType<Guid>().Distinct().ToArray();
        var users = await ReportUserPresentation.ReadAsync(db, [requesterId], publicIds, ct: ct);
        static NotificationTaskActorDto FromAccount(ReportUserIdentity user) => new(user.Id, user.Username, user.PersonName)
        {
            AccountDisplayName = user.AccountDisplayName
        };
        NotificationTaskActorDto? Actor(string? kind, Guid? id) => kind switch
        {
            "System" => new(null, "SATAxis", "", IsSystem: true),
            "Human" when id.HasValue => users.Find(user => user.Id == id.Value) is { } user
                ? FromAccount(user) : new(id, "Usuario no disponible", ""),
            _ => null
        };

        var initiator = Actor(context?.InitiatorKind, context?.InitiatorUserId);
        var requester = users.Find(user => user.InternalId == requesterId) is { } requesterUser
            ? FromAccount(requesterUser)
            : initiator is { IsSystem: false } ? initiator : null;
        return new(requester, initiator, Actor(context?.AuthorKind, context?.AuthorUserId));
    }

    private static async Task<(string? Author, string? Initiator)> ReasonActorsAsync(
        SataxisDbContext db, OperationReasonContext? context, CancellationToken ct)
    {
        if (context is null) return (null, null);
        var ids = new[] { context.AuthorUserId, context.InitiatorUserId }.Where(x => x.HasValue)
            .Select(x => x!.Value).Distinct().ToArray();
        var users = await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Username, ct);
        string? Actor(string kind, Guid? id) => kind switch
        {
            "System" => "SATAxis",
            "Human" when id.HasValue => users.GetValueOrDefault(id.Value) ?? "Usuario no disponible",
            _ => null
        };
        return (Actor(context.AuthorKind, context.AuthorUserId), Actor(context.InitiatorKind, context.InitiatorUserId));
    }

    internal static string Summary(NotificationContextDto context, string result)
    {
        var parts = new List<string> { context.Operation + (context.Resource.Length > 0 ? $" · {context.Resource}." : "."), result };
        if (context.RequestReason.Length > 0) parts.Add($"Motivo de la solicitud: {context.RequestReason}");
        if (context.Observations.Length > 0) parts.Add($"Observaciones: {context.Observations}");
        if (context.Changes.Count > 0) parts.Add("Cambios: " + string.Join("; ", context.Changes.Select(value => $"{value.Field}: «{value.Before}» → «{value.After}»")));
        var text = string.Join("\n", parts.Where(value => !string.IsNullOrWhiteSpace(value)));
        return text[..Math.Min(text.Length, 4000)];
    }

    internal static string ResultTitleLabel(NotificationContextDto context)
    {
        if (!string.Equals(context.Operation, "Ejecutar proceso", StringComparison.Ordinal)) return context.Operation;
        if (!string.IsNullOrWhiteSpace(context.Resource)) return context.Resource;
        if (string.IsNullOrWhiteSpace(context.Observations)) return "Proceso";

        var firstLine = context.Observations.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault()?.TrimEnd('.');
        if (string.IsNullOrWhiteSpace(firstLine)) return "Proceso";
        return firstLine[..Math.Min(firstLine.Length, 180)];
    }

    internal static string AccessTitleResource(AccessRemediationTask task)
    {
        var names = ChangeReferenceNames.Read(task.ChangeReferenceNamesJson);
        var parts = new[] { names.Find<Account>(task.AccountId)?.Name,
            names.Find<BusinessApplication>(task.BusinessApplicationId)?.Name, names.Find<Connector>(task.ConnectorId)?.Name };
        var resource = string.Join(" / ", parts.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal));
        return resource.Length == 0 ? task.TaskNumber : resource;
    }

    internal static string ResultTitle(string label, string outcome)
    {
        var eventLabel = AccessTaskOperationLabels.Result(label);
        return outcome == "finalizado" ? eventLabel : $"{eventLabel}: {outcome}";
    }

    internal static string CanonicalResultTitle(string title)
    {
        var separator = title.LastIndexOf(':');
        if (separator < 0) return AccessTaskOperationLabels.Result(title.Trim());
        var outcome = title[(separator + 1)..].Trim();
        if (outcome is not ("finalizado" or "finalizado con error" or "finalizado con advertencias" or "cancelado"))
            return AccessTaskOperationLabels.Result(title.Trim());
        return ResultTitle(title[..separator].Trim(), outcome);
    }

    internal static string CanonicalTitle(string kind, string title) => (kind, title) switch
    {
        ("ProcessResult", _) => CanonicalResultTitle(title),
        ("ApprovalPending", "Tienes una solicitud pendiente de aprobación" or "Solicitud pendiente de aprobación") => "Solicitud de aprobación",
        (AccessRemediationReasonPending.NotificationKind, "Ingreso de motivo") => "Motivo requerido",
        (OrganizationalNoticeContext.Kind, "Traslado efectivo") => OrganizationalNoticeContext.MovementStartedTitle,
        (OrganizationalNoticeContext.Kind, "Retorno efectivo") => OrganizationalNoticeContext.ReturnStartedTitle,
        ("ConnectorFailure", "Falló la captura del Conector") => "Captura de datos del Conector: finalizada con errores",
        ("ConnectorFailure", "Falló la sincronización del Conector") => "Sincronización de datos del Conector: finalizada con errores",
        ("ConnectorRecovery", "Fallo de sincronización solucionado") => "Sincronización de datos del Conector: recuperada",
        ("AccessVerificationResult", "Verificación del cambio finalizada") => "Verificación de acceso registrada",
        ("AccessExecutionResult", "Cambio de acceso ejecutado") => "Ejecución de acceso registrada",
        _ => title.Trim()
    };

    internal static string ProcessResultTitle(string title, string? operation)
    {
        if (string.IsNullOrWhiteSpace(operation) || operation == "Ejecutar proceso") return title;
        if (title == "Proceso") return ResultTitle(operation, "finalizado");
        return title.StartsWith("Proceso:", StringComparison.Ordinal)
            ? ResultTitle(operation, title["Proceso:".Length..].Trim())
            : title;
    }

    // El resumen breve describe el hecho histórico. Un reintento o una verificación
    // posterior no puede sustituir el resultado de un aviso anterior.
    private static string EventSummary(NotificationOccurrence source) => source.Kind switch
    {
        "ApprovalPending" => "Se solicitó aprobación para realizar este cambio.",
        "ApprovalResolved" => source.Severity == "Success" ? "Se completaron todos los niveles de aprobación."
            : "La solicitud fue rechazada.",
        "ProcessResult" => source.Severity switch
        {
            "Success" => "El proceso finalizó correctamente.",
            "Error" => "El proceso finalizó con error.",
            _ => "Se registró el resultado de la ejecución."
        },
        "AccessExecutionResult" => source.Severity == "Error" ? "La ejecución del cambio terminó con error."
            : "Se registró el resultado de ejecutar el cambio.",
        "AccessVerificationResult" => source.Severity == "Error" ? "La verificación posterior terminó con error."
            : "Se registró el resultado de la verificación posterior.",
        _ => source.Summary
    };

    private static async Task<string> RequesterAsync(SataxisDbContext db, long? id, CancellationToken ct) => !id.HasValue ? ""
        : await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(value => value.Id == id)
            .Select(value => value.DisplayName != "" ? value.DisplayName : value.Username).SingleOrDefaultAsync(ct) ?? "";

    private static JsonDocument Parse(string? json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }

    private static string Value(JsonElement root, string property)
    {
        if (root.ValueKind != JsonValueKind.Object) return "";
        var element = root.EnumerateObject().FirstOrDefault(value => value.Name.Equals(property, StringComparison.OrdinalIgnoreCase)).Value;
        return element.ValueKind switch
        {
            JsonValueKind.String => property == "Status" ? element.GetString() switch { "Active" => "Activo", "Inactive" => "Inactivo", var text => text ?? "" } : element.GetString() ?? "",
            JsonValueKind.True => "Sí", JsonValueKind.False => "No", _ => ""
        };
    }
}
