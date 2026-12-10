using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class AgileCatalogNotice
{
    internal static async Task<PublicEntity> EntityAsync(SataxisDbContext db, string type, long id, CancellationToken ct) => type switch
    {
        nameof(AgileTribe) => await db.AgileTribes.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct),
        nameof(AgileSquad) => await db.AgileSquads.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct),
        nameof(AgileChapter) => await db.AgileChapters.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct),
        nameof(AgileGuild) => await db.AgileGuilds.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct),
        nameof(AgileRole) => await db.AgileRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct),
        _ => throw new InvalidOperationException("El recurso no identifica una raíz de catálogo Agile.")
    };

    internal static Task<PublicEntity> StructureAsync(SataxisDbContext db, string kind, long id, CancellationToken ct)
        => EntityAsync(db, "Agile" + kind, id, ct);

    internal static async Task<CatalogResponsibilityNotice.Snapshot> ReadAudienceAsync(SataxisDbContext db, PublicEntity entity, CancellationToken ct)
    {
        var result = await CatalogResponsibilityNotice.ReadAsync(db, entity, ct);
        if (entity is not AgileRole role) return result;
        var contexts = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().Where(x => x.AgileRoleId == role.Id && !x.IsDeleted)
            .ToArrayAsync(ct);
        var owners = new List<CatalogResponsibilityNotice.Owner>();
        foreach (var context in contexts.DistinctBy(x => (x.StructureType, x.StructureId)))
        {
            var structure = await StructureAsync(db, context.StructureType, context.StructureId, ct);
            var snapshot = await CatalogResponsibilityNotice.ReadAsync(db, structure, ct);
            owners.AddRange(snapshot.Owners.Select(owner => owner with { Function = owner.Function + " en " + snapshot.Name }));
        }
        return result with { Owners = owners.Distinct().ToArray() };
    }

    internal static async Task CaptureRootAsync(SataxisDbContext db, string type, long id, long taskId,
        CatalogResponsibilityNotice.Snapshot? before, CancellationToken ct)
    {
        var entity = await EntityAsync(db, type, id, ct);
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId]).AsNoTracking().SingleAsync(ct);
        var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
        var people = scope?.PersonScopes.Keys.ToArray() ?? [];
        var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, before, await ReadAudienceAsync(db, entity, ct), ct);
        await FormalCatalogNotice.CaptureAsync(db, entity, Operations(task), people, ct, taskId, contextualRecipients: recipients,
            beforeValues: before?.PublicValues);
    }

    internal static async Task<string> ConfigurationNameAsync(SataxisDbContext db, AgileStructureRoleConfiguration configuration, CancellationToken ct)
    {
        var role = await db.AgileRoles.IgnoreQueryFilters().Where(x => x.Id == configuration.AgileRoleId).Select(x => x.Name).SingleAsync(ct);
        var structure = await StructureAsync(db, configuration.StructureType, configuration.StructureId, ct);
        return role + " en " + (await CatalogResponsibilityNotice.ReadAsync(db, structure, ct)).Name;
    }

    internal static async Task CaptureConfigurationAsync(SataxisDbContext db, AgileStructureRoleConfiguration configuration,
        long taskId, IReadOnlyCollection<long> people, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId]).AsNoTracking().SingleAsync(ct);
        var operations = Operations(task).Select(operation => operation switch
        {
            ExecutionOperationTypes.AssignRelation => ExecutionOperationTypes.AssignStructureRole,
            ExecutionOperationTypes.RemoveRelation => ExecutionOperationTypes.RemoveStructureRole,
            ExecutionOperationTypes.Activate => ExecutionOperationTypes.ActivateStructureRole,
            ExecutionOperationTypes.Deactivate => ExecutionOperationTypes.DeactivateStructureRole,
            ExecutionOperationTypes.UpdateAttributes => ExecutionOperationTypes.UpdateStructureRoleValidity,
            ExecutionOperationTypes.ChangeTechnicalComposition => ExecutionOperationTypes.ChangeTechnicalComposition,
            _ => throw new InvalidOperationException("La configuración Agile no conserva su operación de negocio.")
        }).Distinct().ToArray();
        var structure = await StructureAsync(db, configuration.StructureType, configuration.StructureId, ct);
        var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, structure, ct), ct);
        await FormalCatalogNotice.CaptureAsync(db, configuration, operations, people, ct, taskId, contextualRecipients: recipients,
            noticeActions: operations.Select(operation => new ModelChangePolicyScope(nameof(AgileRole), operation)).ToArray());
    }

    internal static async Task CaptureAssignmentAsync(SataxisDbContext db, PersonAgileRoleAssignment assignment,
        long taskId, bool removal, CancellationToken ct, bool validity = false, string? planOperation = null)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId]).AsNoTracking().SingleAsync(ct);
        // El alta integral y las continuaciones conservan el hecho de su comando superior.
        if (task.RequestSource == PersonDefinitionContinuation.Source) return;
        var person = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == assignment.PersonId, ct);
        var structureId = assignment.StructureType switch
        {
            "Tribe" => assignment.TribeId, "Squad" => assignment.SquadId,
            "Chapter" => assignment.ChapterId, "Guild" => assignment.GuildId,
            _ => throw new InvalidOperationException("La asignación no identifica un tipo de estructura Agile válido.")
        };
        var structure = await StructureAsync(db, assignment.StructureType,
            structureId ?? throw new InvalidOperationException("La asignación no conserva su estructura Agile concreta."), ct);
        var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, structure, ct), ct);
        CatalogResponsibilityNotice.Merge(recipients, await CatalogResponsibilityNotice.ForPeopleAsync(db, [(person.Id, "Persona de la asignación Agile")], ct));
        var operation = (validity ? "ExtendAgileAssignmentIn" : removal ? "RemoveAgileAssignmentIn" : "AssignAgileRoleIn") + assignment.StructureType;
        var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
        var people = scope?.PersonScopes.Values.Any(x => x.HasTechnicalTargets) == true ? new[] { person.Id } : [];
        var description = planOperation switch
        {
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.ExtendValidity => "Prórroga de vigencia de asignación Agile",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.EditValidity => "Edición de vigencia de asignación Agile",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.CancelFuture => "Cancelación de programación Agile",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.CancelClosure => "Cancelación de cierre programado Agile",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.Close => "Registro del cierre de asignación Agile según su fecha efectiva",
            _ => !removal && !validity && assignment.StartDate > DateTimeOffset.UtcNow ? "Registro de asignación Agile futura; todavía no comenzó su vigencia" : null
        };
        var structureName = (await CatalogResponsibilityNotice.ReadAsync(db, structure, ct)).Name;
        var roleName = await db.AgileRoles.IgnoreQueryFilters().Where(x => x.Id == assignment.AgileRoleId).Select(x => x.Name).SingleOrDefaultAsync(ct);
        var personName = SATAxis.Application.Notifications.NotificationEventTitles.Text(person.FullName, 120);
        var target = $"asignación Agile de {personName}";
        var located = target + $" en {SATAxis.Application.Notifications.NotificationEventTitles.Text(structureName, 120)}";
        var fact = planOperation switch
        {
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.ExtendValidity => $"Vigencia de {target} ampliada",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.EditValidity => $"Vigencia de {target} modificada",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.CancelFuture => $"Asignación Agile programada de {personName} cancelada",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.CancelClosure => $"Cierre programado de {target} cancelado",
            SATAxis.Application.Agile.AgileAssignmentPlanOperations.Close => assignment.EndDate > DateTimeOffset.UtcNow
                ? $"Cierre de {target} programado" : $"Asignación Agile de {personName} finalizada",
            _ when validity => $"Vigencia de {target} ampliada",
            _ when removal => $"Asignación Agile de {personName} retirada",
            _ when assignment.StartDate > DateTimeOffset.UtcNow => "Asignación" + located["asignación".Length..] + " programada",
            _ => SATAxis.Application.Notifications.NotificationEventTitles.Named("Rol Agile", roleName)
                + $" asignado a {personName} en {SATAxis.Application.Notifications.NotificationEventTitles.Text(structureName, 120)}"
        };
        await FormalCatalogNotice.CaptureAsync(db, person, [operation], people, ct, taskId,
            relationship: assignment, contextualRecipients: recipients, appliedActionLabel: description, factTitle: fact);
    }

    private static string[] Operations(ExecutionQueueItem task)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        return payload.RootElement.TryGetProperty("operationTypes", out var operations) && operations.ValueKind == JsonValueKind.Array
            ? operations.Deserialize<string[]>() ?? throw new InvalidOperationException("La tarea Agile no conserva sus operaciones.")
            : [task.OperationType];
    }
}
