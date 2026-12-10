using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class TemporalCatalogNotice
{
    private static readonly string[] AgileSources = [nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter),
        nameof(AgileGuild), nameof(AgileRole), nameof(AgileStructureRoleConfiguration), nameof(PersonAgileRoleAssignment)];

    internal static bool IsAuthorization(ExecutionQueueItem task) => task.JobType == ExecutionQueueTypes.AccessModelReconciliation
        && task.RequestSource == "SATAxis.AgileValidityAuthorization" && task.EntityType.StartsWith("AgileStartAuthorization:", StringComparison.Ordinal);

    internal static bool IsUnstartedCancelledClock(ExecutionQueueItem task)
    {
        if (task.Status != ExecutionQueueStatuses.Cancelled || task.Attempts != 0 || task.StartedAt.HasValue || !IsTask(task)) return false;
        return task.EntityType.Split(':')[0] switch
        {
            "AgileActivation" => task.RequestSource == "SATAxis.AgileValidity",
            "AgileExpiration" or "AgileValidityExtension" => task.RequestSource == "SATAxis.AgileExpiration",
            "AccessPolicyExceptionExpiration" => task.RequestSource == "SATAxis.AccessPolicyException",
            _ => false
        };
    }

    internal static bool IsTask(ExecutionQueueItem task)
    {
        var parts = task.EntityType.Split(':');
        return task.JobType == ExecutionQueueTypes.AccessModelReconciliation && task.EntityId is > 0
            && (task.EntityType == TechnicalAccessExpirationRegistration.Entity
                    && task.RequestSource == TechnicalAccessExpirationRegistration.Source && task.OperationType == ExecutionOperationTypes.Expire
                || parts.Length == 3 && parts[0] is "AgileActivation" or "AgileExpiration" or "AgileValidityExtension"
                    && AgileSources.Contains(parts[1], StringComparer.Ordinal) && long.TryParse(parts[2], out _)
                || parts.Length == 2 && parts[0] == "AccessPolicyExceptionExpiration" && long.TryParse(parts[1], out _));
    }

    internal static bool Matches(ExecutionQueueItem task, string sourceType, long sourceId)
    {
        if (task.EntityType == TechnicalAccessExpirationRegistration.Entity)
            return TechnicalAccessExpirationRegistration.Matches(task, sourceType, sourceId);
        if (!IsTask(task) || task.EntityId != sourceId) return false;
        var parts = task.EntityType.Split(':');
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var exception = parts[0] == "AccessPolicyExceptionExpiration";
        var field = parts[0] == "AgileActivation" ? "activationAt" : "expirationAt";
        return (exception ? sourceType == nameof(AccessPolicyException) && task.RequestSource == "SATAxis.AccessPolicyException"
                : parts[1] == sourceType && payload.RootElement.GetProperty("sourceType").GetString() == sourceType
                    && task.RequestSource == (parts[0] == "AgileActivation" ? "SATAxis.AgileValidity" : "SATAxis.AgileExpiration"))
            && payload.RootElement.TryGetProperty(field, out var date) && date.TryGetDateTimeOffset(out var boundary)
            && (boundary.UtcTicks - (exception ? 1 : 0)).ToString(System.Globalization.CultureInfo.InvariantCulture) == parts[^1]
            && boundary <= DateTimeOffset.UtcNow;
    }

    internal static async Task BeginAsync(SataxisDbContext db, long taskId, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId]).AsNoTracking().SingleAsync(ct);
        if (!IsTask(task)) return;
        if (task.EntityType == TechnicalAccessExpirationRegistration.Entity)
        {
            await TechnicalAccessExpirationRegistration.CaptureNoticeAsync(db, task, ct);
            return;
        }
        var parts = task.EntityType.Split(':');
        var type = parts[0] == "AccessPolicyExceptionExpiration" ? nameof(AccessPolicyException) : parts[1];
        if (!Matches(task, type, task.EntityId!.Value)) throw new InvalidOperationException("La transición no conserva su fuente y fecha efectivas.");
        var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)
            ?? throw new InvalidOperationException("La transición no conserva su alcance de accesos.");
        if (scope.EntityType != task.EntityType || scope.EntityId != task.EntityId)
            throw new InvalidOperationException("El alcance de la transición no corresponde a su tarea.");
        PublicEntity entity;
        BaseEntity? relationship = null;
        Dictionary<long, string> recipients;
        if (type == nameof(AccessPolicyException))
        {
            var exception = await db.AccessPolicyExceptions.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId, ct);
            // Una programación sustituida no acredita el vencimiento de la definición actual.
            if (exception.IsDeleted || exception.Status is not ("" or "Active" or "Activo" or "Approved") || exception.ExpiresAt.UtcTicks.ToString() != parts[^1]) return;
            entity = exception;
            recipients = await AccessExceptionCatalogNotice.RecipientsAsync(db, exception, ct);
        }
        else
        {
            (entity, relationship, recipients) = await AgileResourceAsync(db, type, task.EntityId.Value, ct);
        }
        var label = parts[0] == "AgileActivation" ? "Inicio efectivo de vigencia Agile"
            : type == nameof(AccessPolicyException) ? "Vencimiento efectivo de excepción de acceso" : "Fin efectivo de vigencia Agile";
        var titleSubject = await TitleSubjectAsync(db, entity, relationship, ct);
        var transition = (parts[0] == "AgileActivation" ? "Inicio efectivo de vigencia de " : "Vencimiento efectivo de ") + titleSubject;
        await FormalCatalogNotice.CaptureAsync(db, entity, [task.OperationType], scope.PersonScopes.Keys.ToArray(), ct, taskId,
            relationship: relationship, contextualRecipients: recipients, temporalAction: label, factTitle: transition);
    }

    private static async Task<string> TitleSubjectAsync(SataxisDbContext db, PublicEntity entity, BaseEntity? relationship, CancellationToken ct)
    {
        if (entity is Person person && relationship is PersonAgileRoleAssignment assignment)
        {
            var id = assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId;
            var structure = await AgileCatalogNotice.StructureAsync(db, assignment.StructureType, id!.Value, ct);
            var name = (await CatalogResponsibilityNotice.ReadAsync(db, structure, ct)).Name;
            return $"asignación Agile de {SATAxis.Application.Notifications.NotificationEventTitles.Text(person.FullName, 120)} en {SATAxis.Application.Notifications.NotificationEventTitles.Text(name, 120)}";
        }
        Func<string, string?, string> named = SATAxis.Application.Notifications.NotificationEventTitles.Named;
        return entity switch
        {
            AgileTribe x => named("Tribe", x.Name), AgileSquad x => named("Squad", x.Name),
            AgileChapter x => named("Chapter", x.Name), AgileGuild x => named("Guild", x.Name),
            AgileRole x => named("Rol Agile", x.Name),
            AgileStructureRoleConfiguration x => "configuración de " + named("Rol Agile", await db.AgileRoles.IgnoreQueryFilters()
                .Where(role => role.Id == x.AgileRoleId).Select(role => role.Name).SingleOrDefaultAsync(ct))
                + " en " + SATAxis.Application.Notifications.NotificationEventTitles.Text((await CatalogResponsibilityNotice.ReadAsync(db,
                    await AgileCatalogNotice.StructureAsync(db, x.StructureType, x.StructureId, ct), ct)).Name, 120),
            AccessPolicyException => "Excepción de Acceso",
            _ => throw new InvalidOperationException("La transición no tiene un recurso admitido para su título.")
        };
    }

    private static async Task<(PublicEntity Entity, BaseEntity? Relationship, Dictionary<long, string> Recipients)> AgileResourceAsync(
        SataxisDbContext db, string type, long id, CancellationToken ct)
    {
        if (type == nameof(PersonAgileRoleAssignment))
        {
            var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct);
            var person = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == assignment.PersonId, ct);
            var structureId = assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId
                ?? throw new InvalidOperationException("La asignación no conserva su estructura Agile.");
            var structure = await AgileCatalogNotice.StructureAsync(db, assignment.StructureType, structureId, ct);
            var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, structure, ct), ct);
            CatalogResponsibilityNotice.Merge(recipients, await CatalogResponsibilityNotice.ForPeopleAsync(db, [(person.Id, "Persona de la asignación Agile")], ct));
            return (person, assignment, recipients);
        }
        PublicEntity entity = type == nameof(AgileStructureRoleConfiguration)
            ? await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct)
            : await AgileCatalogNotice.EntityAsync(db, type, id, ct);
        var audience = entity is AgileStructureRoleConfiguration configuration
            ? await CatalogResponsibilityNotice.ReadAsync(db,
                await AgileCatalogNotice.StructureAsync(db, configuration.StructureType, configuration.StructureId, ct), ct)
            : await AgileCatalogNotice.ReadAudienceAsync(db, entity, ct);
        return (entity, null, await CatalogResponsibilityNotice.RecipientsAsync(db, null, audience, ct));
    }
}
