using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class NotificationPublisher(SataxisDbContext db)
{
    internal async Task PublishAsync(NotificationOccurrence occurrence, IEnumerable<long> recipients, string reason, CancellationToken ct,
        IReadOnlyDictionary<long, string>? receiptReasons = null)
    {
        var emailCandidates = recipients.Distinct().ToArray();
        var existing = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == occurrence.EventKey)
            ?? await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.EventKey == occurrence.EventKey, ct);
        if (existing is not null && occurrence.Kind is not ("ApprovalPending" or AccessRemediationReasonPending.NotificationKind))
        {
            if (await NotificationEmailPreparation.CanPrepareRecoveryAsync(db, occurrence, ct))
                await NotificationEmailPreparation.FromOccurrenceAsync(db, existing, emailCandidates, ct);
            return;
        }
        await NotificationEmailPreparation.FromOccurrenceAsync(db, existing ?? occurrence, emailCandidates, ct);
        if (existing is null)
        {
            await SATAxis.Infrastructure.Persistence.NotificationFollowUpPersistence.CaptureAccessCycleAsync(db, occurrence, ct);
            db.NotificationOccurrences.Add(occurrence);
        }
        else occurrence = existing;
        var delivered = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == occurrence.Id)
            .Select(x => x.RecipientSysUserId).ToListAsync(ct);
        delivered.AddRange(db.UserNotifications.Local.Where(x => ReferenceEquals(x.Occurrence, occurrence)
            || occurrence.Id > 0 && x.NotificationOccurrenceId == occurrence.Id).Select(x => x.RecipientSysUserId));
        var count = 0;
        foreach (var userId in emailCandidates)
        {
            if (delivered.Contains(userId)) continue;
            var roles = await new NotificationAccessPolicy(db).RolesAsync(userId, ct);
            var canReceiveApproval = occurrence.Kind == "ApprovalPending" && occurrence.ApprovalWorkflowId.HasValue
                && await db.SysUsers.AnyAsync(user => user.Id == userId && user.IsActive, ct);
            var canReceiveBasic = (OrganizationalNoticeMetadata.IsOrganizational(occurrence) || CatalogModelNotice.IsCatalog(occurrence) || IndependentProcessNotice.IsNotice(occurrence)
                || CatalogControlNotice.IsRequestControl(occurrence) || CatalogRequestAttentionNotice.IsNotice(occurrence) || CatalogRequestAttentionNotice.IsFinal(occurrence))
                && receiptReasons is not null && receiptReasons.ContainsKey(userId)
                && await db.SysUsers.AnyAsync(user => user.Id == userId && user.IsActive, ct);
            if (!canReceiveBasic && !canReceiveApproval && !NotificationAccessPolicy.CanView(roles, occurrence.PermissionModule))
            {
                db.NotificationLogger?.LogWarning("No se entregó el aviso {Evento} al usuario {Usuario}: sin usuario activo o acceso vigente.", occurrence.EventKey, userId);
                continue;
            }
            db.UserNotifications.Add(new UserNotification { Occurrence = occurrence, RecipientSysUserId = userId,
                ReceiptReason = ReceiptReasonSummary(receiptReasons?.GetValueOrDefault(userId) ?? reason) });
            delivered.Add(userId);
            count++;
        }
        if (count == 0 && delivered.Count == 0)
            db.NotificationLogger?.LogInformation("Evento {Evento} registrado sin destinatarios notificables. No se redistribuirá el historial.", occurrence.EventKey);
    }

    private static string ReceiptReasonSummary(string reason)
    {
        if (reason.Length <= UserNotification.ReceiptReasonMaximumLength) return reason;
        var length = UserNotification.ReceiptReasonMaximumLength - 1;
        if (char.IsHighSurrogate(reason[length - 1])) length--;
        return reason[..length] + "…";
    }

    internal async Task<long[]> UsersForPersonAsync(long? personId, CancellationToken ct)
    {
        if (!personId.HasValue || !await ApprovalWorkflowCapacity.HasActiveIdentityAsync(db, personId, ct)) return [];
        var users = await (from user in db.SysUsers
                           join person in db.Persons on user.PersonId equals person.Id
                           where person.Id == personId.Value && user.IsActive
                           select user.Id).Take(2).ToArrayAsync(ct);
        if (users.Length == 1) return users;
        db.NotificationLogger?.LogWarning("No se pudo notificar a la Persona {Persona}: {Motivo}.", personId, users.Length == 0 ? "sin usuario activo" : "vínculo de usuario ambiguo");
        return [];
    }

    internal async Task<long[]> TechnicalRecipientsAsync(long connectorId, CancellationToken ct)
        => (await TechnicalReceiptReasonsAsync(connectorId, ct)).Keys.ToArray();

    internal async Task<Dictionary<long, string>> TechnicalReceiptReasonsAsync(long connectorId, CancellationToken ct)
    {
        var connector = await db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == connectorId)
            .Select(x => new { x.TechnicalOwnerPersonId, PlatformOwner = x.TechnicalConnection.TechnicalPlatform!.TechnicalOwnerPersonId }).SingleOrDefaultAsync(ct);
        var candidates = new Dictionary<long, string>();
        if (connector is not null)
        {
            if (!connector.TechnicalOwnerPersonId.HasValue) db.NotificationLogger?.LogInformation("El Conector {Conector} no tiene responsable técnico propio configurado.", connectorId);
            if (!connector.PlatformOwner.HasValue) db.NotificationLogger?.LogInformation("La Plataforma del Conector {Conector} no tiene responsable técnico configurado.", connectorId);
            foreach (var user in await UsersForPersonAsync(connector.TechnicalOwnerPersonId, ct)) candidates[user] = "Responsable técnico del Conector";
            foreach (var user in await UsersForPersonAsync(connector.PlatformOwner, ct))
                candidates[user] = candidates.TryGetValue(user, out var existingReason) ? existingReason + " y de su Plataforma" : "Responsable técnico de la Plataforma del Conector";
        }
        var eligible = new Dictionary<long, string>();
        foreach (var candidate in candidates)
            if (NotificationAccessPolicy.CanView(await new NotificationAccessPolicy(db).RolesAsync(candidate.Key, ct), "connectors")) eligible.Add(candidate.Key, candidate.Value);
            else db.NotificationLogger?.LogWarning("No se entregará al responsable {Usuario} del Conector {Conector}: sin permiso vigente.", candidate.Key, connectorId);
        if (eligible.Count > 0) return eligible;
        var parameter = await db.SystemParameters.AsNoTracking().Where(x => x.Key == UserNotificationCenterService.GeneralOwnerKey).Select(x => x.Value).SingleOrDefaultAsync(ct);
        if (!Guid.TryParse(parameter, out var owner))
        {
            db.NotificationLogger?.LogWarning("No se enviará la alerta del Conector {Conector}: no hay responsables notificables ni responsable técnico general configurado.", connectorId);
            return [];
        }
        var personId = await db.Persons.Where(x => x.PublicId == owner).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!personId.HasValue) db.NotificationLogger?.LogWarning("No se enviará la alerta del Conector {Conector}: la Persona del responsable general ya no existe.", connectorId);
        return (await UsersForPersonAsync(personId, ct)).ToDictionary(user => user, _ => "Responsable técnico general: derivación porque ningún responsable del Conector o de su Plataforma puede recibir la alerta");
    }
}
