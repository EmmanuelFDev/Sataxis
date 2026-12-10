using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationEventSummaryQuery
{
    private sealed record ModelNoticeInput(string JobType, string OperationType, string EntityType, long? EntityId,
        string PayloadJson, string? BeforeJson, string? AfterJson, string Names, ExecutionQueueItem? Execution)
    {
        internal static ModelNoticeInput FromJob(ExecutionQueueItem job, AccessChangeEntitySnapshot? snapshot)
            => new(job.JobType, job.OperationType, job.EntityType, job.EntityId, job.PayloadJson,
                snapshot?.BeforeJson, snapshot?.AfterJson, snapshot?.ChangeReferenceNamesJson ?? job.ChangeReferenceNamesJson, job);

        internal static ModelNoticeInput FromRequest(ModelChangeRequest request, ModelChangeSnapshot snapshot)
        {
            using var payload = Parse(request.PayloadJson);
            return new(Text(payload.RootElement, "jobType"), request.OperationType, request.EntityType, request.EntityId,
                request.PayloadJson, snapshot.BeforeJson, snapshot.AfterJson, snapshot.ChangeReferenceNamesJson, null);
        }
    }

    private async Task<NotificationEventSummaryDto> ModelAsync(NotificationOccurrence source, ModelNoticeInput item,
        ApprovalWorkflow? flow, CancellationToken ct)
    {
        using var payload = Parse(item.PayloadJson);
        using var before = Parse(item.BeforeJson ?? Text(payload.RootElement, "beforeJson"));
        using var after = Parse(item.AfterJson ?? Text(payload.RootElement, "afterJson"));
        using var definition = Parse(Text(payload.RootElement, "modelDefinitionJson"));
        var original = ModelChangeReviewProjection.Profile(before.RootElement, false);
        var proposed = ModelChangeReviewProjection.Profile(after.RootElement, true);
        var commandVariant = Text(payload.RootElement, "operationVariant");
        var isMovementTransition = item.Execution is not null && ModelChangeReviewProjection.IsMovementTransition(item.Execution);
        var transition = item.Execution is null ? null : await ModelChangeReviewProjection.ReadTransitionAsync(db, item.Execution, payload.RootElement, ct);
        if (commandVariant == PersonDefinitionModelCommand.Creation)
            proposed = ModelChangeReviewProjection.Property(after.RootElement, "person");
        var baseline = original.ValueKind == JsonValueKind.Object && original.EnumerateObject().Any() ? original : proposed;
        var entity = await ResourceAsync(item.EntityType, item.EntityId, ct);
        if (entity is AccessRemediationTask access) return await AccessAsync(access, ct);
        var names = ChangeReferenceNames.Read(item.Names);
        var resource = SnapshotName(baseline);
        if (resource.Length == 0) resource = names.Find(item.EntityType, item.EntityId)?.Name
            ?? (ChangeReferenceNames.Target(item.EntityType, item.EntityId) is null ? Name(entity) : "");
        var primary = Link(entity);
        var operation = AccessTaskOperationLabels.ModelFromPayload(item.JobType, item.OperationType, item.EntityType, item.PayloadJson);
        if (flow is not null)
        {
            var requirement = ModelChangeApprovalRequirements.Read(item.PayloadJson).SingleOrDefault(x => x.FlowKey == flow.OperationType);
            if (requirement is not null) operation = AccessTaskOperationLabels.Model(item.JobType, requirement.OperationType, requirement.EntityType ?? item.EntityType, item.EntityType);
        }
        if (commandVariant == ManualBusinessActionService.Variant)
            return await ManualActionAsync(item, operation, resource, primary, proposed, ct);
        var facts = new List<NotificationEventFactDto>();

        if (commandVariant == PersonDefinitionModelCommand.OrganizationalAssignment)
        {
            var assignment = ModelChangeReviewProjection.Property(after.RootElement, "assignment");
            AddFact(facts, "Unidad/Posición", names.Name("organizationUnitPositionId", ModelChangeReviewProjection.Property(assignment, "organizationUnitPositionId")) ?? "");
            AddDate(facts, "Desde", assignment, "validFrom");
            AddDate(facts, "Hasta", assignment, "validTo");
        }
        if (commandVariant == PersonDefinitionModelCommand.AdditionalRole)
        {
            AddFact(facts, "Rol Laboral", names.Name("laborRoleId", ModelChangeReviewProjection.Property(after.RootElement, "laborRoleId")) ?? "");
            AddDate(facts, "Desde", after.RootElement, "validFrom");
        }
        if (commandVariant == PersonDefinitionModelCommand.Creation)
        {
            foreach (var (field, label) in new[] { ("organizationalAssignments", "Asignaciones organizativas"), ("agileRoleAssignments", "Asignaciones Agile"), ("laborRoleIds", "Roles adicionales") })
                AddPositiveCount(facts, label, ModelChangeReviewProjection.Property(after.RootElement, field));
        }

        if (item.EntityType is nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment)
            or nameof(PersonAgileRoleAssignment))
        {
            var personId = transition?.PersonId ?? Id(baseline, "personId");
            var person = await ResourceAsync(nameof(Person), personId, ct);
            resource = names.Find<Person>(personId)?.Name ?? "";
            primary = Link(person);
        }
        switch (item.EntityType)
        {
            case nameof(PersonOrganizationalAssignment):
                var movement = transition?.Movement ?? (item.Execution is null ? null :
                    await ModelChangeReviewProjection.ReadMovementAsync(db, item.Execution, commandVariant, definition.RootElement, baseline, ct));
                if (movement is not null)
                {
                    AddFact(facts, "Destino", PositionName(names, movement.DestinationId));
                    AddDate(facts, transition?.DateLabel ?? "Fecha solicitada", movement.EffectiveAt);
                    AddDate(facts, "Retorno previsto", movement.ReturnAt);
                    if (movement.IsManualReturn && !movement.EffectiveAt.HasValue)
                        AddFact(facts, "Fecha solicitada", "Al ejecutar el retorno aprobado");
                }
                else
                {
                    var assignmentPairId = Id(proposed, "organizationUnitPositionId") ?? Id(baseline, "organizationUnitPositionId");
                    AddFact(facts, "Unidad/Posición", PositionName(names, assignmentPairId));
                    AddDate(facts, "Fecha solicitada", definition.RootElement, "EffectiveAt");
                    AddDate(facts, "Retorno previsto", definition.RootElement, "ReturnAt");
                    if (facts.All(x => x.ValueType != "DateTime")) AddAssignmentDate(facts, definition.RootElement, proposed, baseline);
                }
                break;
            case nameof(PersonAdditionalLaborRoleAssignment):
                AddFact(facts, "Rol Laboral", names.Find<LaborRole>(Id(baseline, "laborRoleId"))?.Name ?? "");
                AddFact(facts, "Unidad/Posición", PositionName(names, Id(baseline, "organizationUnitPositionId")));
                AddAssignmentDate(facts, definition.RootElement, proposed, baseline);
                break;
            case nameof(PersonAgileRoleAssignment):
                AddFact(facts, "Rol Agile", names.Find<AgileRole>(Id(baseline, "agileRoleId"))?.Name ?? "");
                AddAgileStructure(facts, baseline, names);
                AddAssignmentDate(facts, definition.RootElement, proposed, baseline);
                break;
            case nameof(PositionLaborRole):
                var position = await ResourceAsync(nameof(Position), Id(baseline, "positionId"), ct);
                resource = names.Find<Position>(Id(baseline, "positionId"))?.Name ?? ""; primary = Link(position);
                AddFact(facts, "Rol Laboral", names.Find<LaborRole>(Id(baseline, "laborRoleId"))?.Name ?? "");
                break;
            case nameof(OrganizationUnitPosition):
                var unit = await ResourceAsync(nameof(OrganizationUnit), Id(baseline, "organizationUnitId"), ct);
                resource = names.Find<OrganizationUnit>(Id(baseline, "organizationUnitId"))?.Name ?? ""; primary = Link(unit);
                AddFact(facts, "Posición", names.Find<Position>(Id(baseline, "positionId"))?.Name ?? "");
                break;
            case nameof(OrganizationUnitPositionLaborRole):
                var pairId = Id(baseline, "organizationUnitPositionId");
                resource = PositionName(names, pairId);
                var pair = await PositionAsync(pairId, ct);
                primary = Link(await ResourceAsync(nameof(OrganizationUnit), pair?.OrganizationUnitId, ct));
                AddFact(facts, "Rol Laboral", names.Find<LaborRole>(Id(baseline, "laborRoleId"))?.Name ?? "");
                break;
            case nameof(AgileStructureRoleConfiguration):
                var role = await ResourceAsync(nameof(AgileRole), Id(baseline, "agileRoleId"), ct);
                resource = names.Find<AgileRole>(Id(baseline, "agileRoleId"))?.Name ?? ""; primary = Link(role);
                AddAgileStructure(facts, baseline, names);
                AddAssignmentDate(facts, definition.RootElement, proposed, baseline);
                break;
            case nameof(BusinessApplicationConnector):
                var application = await ResourceAsync(nameof(BusinessApplication), Id(baseline, "businessApplicationId"), ct);
                resource = names.Find<BusinessApplication>(Id(baseline, "businessApplicationId"))?.Name ?? ""; primary = Link(application);
                AddFact(facts, "Conector", names.Find<Connector>(Id(baseline, "connectorId"))?.Name ?? "");
                break;
            case nameof(Account):
                if (ModelChangeReviewProjection.Property(proposed, "personId").ValueKind != JsonValueKind.Undefined)
                {
                    AddFact(facts, "Titular", ModelChangeReviewProjection.Property(proposed, "personId").ValueKind == JsonValueKind.Null
                        ? "Sin titular" : names.Name("personId", ModelChangeReviewProjection.Property(proposed, "personId")) ?? "");
                }
                break;
            case nameof(OrganizationUnit):
                if (item.OperationType == ExecutionOperationTypes.Move)
                {
                    var parentId = Id(proposed, "parentId") ?? Id(proposed, "parentOrganizationUnitId");
                    AddFact(facts, "Destino", parentId.HasValue ? names.Find<OrganizationUnit>(parentId)?.Name ?? "" : "Raíz organizativa");
                }
                break;
            case nameof(CertificationCampaign):
                AddDate(facts, "Fecha solicitada", proposed, "startAt");
                var mode = Text(proposed, "executionMode");
                if (mode.Length == 0) mode = Text(proposed, "schedule") switch
                {
                    "RunNow" => "RunNow", "Once" => "ScheduleOnce", _ when Text(proposed, "recurrenceFrequency").Length > 0 => "Recurring", _ => ""
                };
                AddFact(facts, "Modalidad", mode switch
                {
                    "ScheduleOnce" => "Programación única", "Recurring" => "Programación recurrente", "RunNow" => "Ejecución manual", _ => ""
                });
                break;
            case nameof(SecurityMatrix):
                AddFact(facts, "Versión propuesta", Text(proposed, "versionNumber"));
                AddPositiveCount(facts, "Filas", ModelChangeReviewProjection.Property(proposed, "rowCount"));
                break;
            case nameof(AccessPolicyException):
                var certificationItem = await ResourceAsync(nameof(CertificationItem), Id(baseline, "certificationItemId"), ct) as CertificationItem;
                var deviation = await ResourceAsync(nameof(AccessDeviation), Id(baseline, "accessDeviationId"), ct) as AccessDeviation;
                var affectedId = certificationItem?.PersonId ?? deviation?.PersonId;
                var affectedPerson = await ResourceAsync(nameof(Person), affectedId, ct);
                if (names.Find<Person>(affectedId) is { } affected) { resource = affected.Name; primary = Link(affectedPerson); }
                AddFact(facts, "Acceso", names.Find<TechnicalRole>(certificationItem?.TechnicalRoleId ?? deviation?.TechnicalRoleId)?.Name
                    ?? names.Find<TechnicalPermission>(certificationItem?.TechnicalPermissionId ?? deviation?.TechnicalPermissionId)?.Name ?? "");
                AddDate(facts, "Vencimiento", proposed, "expiresAt");
                break;
        }
        if (isMovementTransition)
            operation = transition?.Operation ?? ModelChangeReviewProjection.MovementTransitionOperation;
        if (item.Execution is not null && !GovernedExecutionQueueJobTypes.Contains(item.JobType))
        {
            var summary = await ExecutionAsync(source, item.Execution, resource, primary, facts, ct);
            return isMovementTransition ? summary with { Operation = operation } : summary;
        }
        if (Text(original, "name") != Text(proposed, "name")) AddFact(facts, "Nombre propuesto", Text(proposed, "name"));
        var status = Text(proposed, "status");
        if (Text(original, "status") != status)
            AddFact(facts, "Estado propuesto", status switch { "Active" => "Activo", "Inactive" => "Inactivo", _ => "" });
        return new(operation, resource, facts.Take(3).ToArray(), primary);
    }

    private async Task<OrganizationUnitPosition?> PositionAsync(long? id, CancellationToken ct)
    {
        if (!id.HasValue || id <= 0) return null;
        if (!positions.TryGetValue(id.Value, out var position))
        {
            position = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            positions[id.Value] = position;
        }
        return position;
    }

    private static string PositionName(ChangeReferenceNames names, long? id)
        => id.HasValue ? names.Find<OrganizationUnitPosition>(id)?.Name ?? "Unidad/Posición no disponible" : "";

    private static void AddAgileStructure(List<NotificationEventFactDto> facts, JsonElement assignment, ChangeReferenceNames names)
    {
        foreach (var (field, type, label) in new[]
        {
            ("tribeId", nameof(AgileTribe), "Tribe"), ("squadId", nameof(AgileSquad), "Squad"),
            ("chapterId", nameof(AgileChapter), "Chapter"), ("guildId", nameof(AgileGuild), "Guild")
        })
            if (Id(assignment, field) is { } id) AddFact(facts, label, names.Find(type, id)?.Name ?? "");
    }

    private static void AddAssignmentDate(List<NotificationEventFactDto> facts, JsonElement definition, JsonElement proposed, JsonElement original)
    {
        AddDate(facts, "Fecha solicitada", definition, "effectiveAt");
        if (facts.Any(x => x.ValueType == "DateTime")) return;
        if (Text(proposed, "validTo") != Text(original, "validTo"))
        {
            if (Text(proposed, "validTo").Length == 0) AddFact(facts, "Vigencia", "Sin fecha de fin");
            else AddDate(facts, "Hasta", proposed, "validTo");
        }
        else AddDate(facts, "Asignación desde", proposed, "validFrom");
    }

    private static string SnapshotName(JsonElement profile)
    {
        var person = string.Join(" ", new[] { Text(profile, "firstName"), Text(profile, "lastName") }.Where(x => x.Length > 0));
        if (person.Length > 0) return person;
        var name = Text(profile, "name");
        if (name.Length == 0) name = Text(profile, "username");
        var code = Text(profile, "code");
        return name.Length > 0 ? name : code;
    }
}
