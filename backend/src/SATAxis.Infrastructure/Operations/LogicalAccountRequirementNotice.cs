using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Intervención y cierre del requisito lógico; el acceso conserva el resultado de su causa.</summary>
internal static class LogicalAccountRequirementNotice
{
    private const string Source = "LogicalAccountRequirement";
    private const string Prefix = "logical-account:";
    private const string CheckpointKey = "logicalAccountNotice";
    private sealed record State(int Cycle, bool Open, long? Assignee, int Intervention, bool Announced);

    internal static bool IsNotice(NotificationOccurrence notice) => notice.SourceType == Source
        && notice.ResourceType == nameof(AccessDeviation) && notice.ResourceId.HasValue
        && notice.Kind is CatalogModelNotice.AttentionKind or CatalogModelNotice.Kind
        && notice.EventKey.StartsWith($"{Prefix}{notice.SourceId:D}:", StringComparison.Ordinal);

    internal static async Task<string[]> ActionableKeysAsync(SataxisDbContext db,
        IReadOnlyCollection<NotificationOccurrence> notices, long userId, CancellationToken ct)
    {
        var ids = notices.Where(IsNotice).Where(x => x.Kind == CatalogModelNotice.AttentionKind)
            .Select(x => x.SourceId).Distinct().ToArray();
        if (ids.Length == 0 || !await new LogicalAccountIncidentAssignment(db).CanResolveAsync(userId, ct)) return [];
        var candidates = await (from task in db.ExecutionQueueItems.IgnoreQueryFilters().AsNoTracking()
                                join incident in db.AccessDeviations.AsNoTracking() on task.EntityId equals (long?)incident.Id
                                where ids.Contains(task.PublicId) && !task.IsDeleted
                                    && task.JobType == ExecutionQueueTypes.LogicalAccountRequirement
                                    && task.EntityType == nameof(AccessDeviation) && task.RequestSource == FormalLogicalAccountCause.RegistrationSource
                                    && incident.AssignedSysUserId == userId
                                    && (incident.Status == AccessDeviationStatuses.Open || incident.Status == AccessDeviationStatuses.InReview)
                                select new { task.PublicId, task.ResultJson, IncidentId = incident.PublicId }).ToArrayAsync(ct);
        var keys = new List<string>();
        foreach (var candidate in candidates)
        {
            using var json = JsonDocument.Parse(string.IsNullOrWhiteSpace(candidate.ResultJson) ? "{}" : candidate.ResultJson);
            if (!json.RootElement.TryGetProperty(CheckpointKey, out var checkpoint)) continue;
            var state = checkpoint.Deserialize<State>();
            if (state is not { Open: true, Announced: true } || state.Assignee != userId) continue;
            var key = $"{Prefix}{candidate.PublicId:D}:attention:{state.Cycle}:{state.Intervention}:{userId}";
            if (notices.Any(x => x.EventKey == key && x.ResourceId == candidate.IncidentId)) keys.Add(key);
        }
        return keys.ToArray();
    }

    internal static async Task CaptureAsync(SataxisDbContext db, AccessDeviation incident, CancellationToken ct, bool requiresAction = true)
    {
        if (NotificationPublicationScope.IsSuppressed || incident.IsDeleted
            || incident.DeviationType is not (AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount)) return;
        if (db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.LogicalAccountNotice:" + incident.PublicId.ToString("D"), ct);
        var rows = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.JobType == ExecutionQueueTypes.LogicalAccountRequirement && x.EntityType == nameof(AccessDeviation)
                && x.EntityId == incident.Id && x.RequestSource == FormalLogicalAccountCause.RegistrationSource)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.RequestedBySysUserId }).ToArrayAsync(ct);
        var local = db.ExecutionQueueItems.Local.Where(x => x.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && x.EntityType == nameof(AccessDeviation) && x.EntityId == incident.Id
            && x.RequestSource == FormalLogicalAccountCause.RegistrationSource).OrderBy(x => x.Id).ToArray();
        var firstId = rows.FirstOrDefault()?.Id ?? local.FirstOrDefault()?.Id;
        if (!firstId.HasValue) return; // No ampliar las otras decisiones sobre Desvíos.
        var coordinator = local.FirstOrDefault(x => x.Id == firstId.Value)
            ?? await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == firstId.Value, ct);
        var json = string.IsNullOrWhiteSpace(coordinator.ResultJson) ? new JsonObject() : JsonNode.Parse(coordinator.ResultJson) as JsonObject ?? new JsonObject();
        var previous = json[CheckpointKey]?.Deserialize<State>();
        var open = incident.Status is AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview;
        if (open && !requiresAction) return;
        if (!open && previous is { Open: false }) return;
        var state = open ? previous is { Open: true } ? previous : new State((previous?.Cycle ?? 0) + 1, true, null, 0, false)
            : previous is null ? new State(1, false, null, 0, false) : previous with { Open = false };
        var recipients = new Dictionary<long, string>();
        string phase;
        if (open)
        {
            var recipient = incident.AssignedSysUserId is { } assigned
                && await new LogicalAccountIncidentAssignment(db).CanResolveAsync(assigned, ct) ? assigned : (long?)null;
            if (state.Announced && state.Assignee == recipient) return;
            if (recipient.HasValue) recipients[recipient.Value] = "Responsable de resolver el Requisito de Cuenta";
            state = state with { Assignee = recipient, Intervention = state.Intervention + 1, Announced = true };
            phase = $"attention:{state.Cycle}:{state.Intervention}:{recipient?.ToString() ?? "unassigned"}";
        }
        else phase = $"resolved:{state.Cycle}";
        var application = incident.BusinessApplicationId.HasValue ? await db.BusinessApplications.IgnoreQueryFilters()
            .Where(x => x.Id == incident.BusinessApplicationId).Select(x => x.Name).SingleOrDefaultAsync(ct) : null;
        var person = incident.PersonId.HasValue ? await db.Persons.IgnoreQueryFilters()
            .Where(x => x.Id == incident.PersonId).Select(x => new { x.FirstName, x.LastName }).SingleOrDefaultAsync(ct) : null;
        var personName = person is null ? null : string.Join(' ', new[] { person.FirstName, person.LastName }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var applicationName = string.IsNullOrWhiteSpace(application) ? "este destino" : application;
        var summaryEmphasis = new[] { personName, application }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Cast<string>().Distinct(StringComparer.Ordinal).ToArray();
        var reference = string.IsNullOrWhiteSpace(incident.DeviationNumber) ? "Requisito de Cuenta" : incident.DeviationNumber;
        if (open) await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            EventKey = $"{Prefix}{coordinator.PublicId:D}:{phase}", SourceType = Source, SourceId = coordinator.PublicId,
            Kind = CatalogModelNotice.AttentionKind, OccurredAt = DateTimeOffset.UtcNow,
            Title = string.IsNullOrWhiteSpace(personName)
                ? "Cuenta receptora pendiente"
                : $"Cuenta pendiente para {personName}",
            Summary = string.IsNullOrWhiteSpace(personName)
                ? $"Definí qué Cuenta recibirá los accesos de {applicationName}."
                : $"Definí qué Cuenta de {personName} recibirá los accesos de {applicationName}.",
            ContextJson = JsonSerializer.Serialize(new { summaryEmphasis }),
            Severity = "Warning", PermissionModule = "access-deviations",
            ResourceType = nameof(AccessDeviation), ResourceId = incident.PublicId, Reference = reference
        }, recipients.Keys, "Intervención en Requisito de Cuenta", ct, recipients);
        var evidenceKey = $"{Prefix}{coordinator.PublicId:D}:{phase}";
        var evidence = db.NotificationOccurrences.Local.FirstOrDefault(x => x.EventKey == evidenceKey);
        var occurredAt = evidence?.OccurredAt ?? DateTimeOffset.UtcNow;
        var cyclePrefix = $"{Prefix}{coordinator.PublicId:D}:attention:{state.Cycle}:";
        foreach (var attention in await db.NotificationOccurrences.Where(x => x.SourceType == Source && x.SourceId == coordinator.PublicId
                     && x.Kind == CatalogModelNotice.AttentionKind && x.EventKey.StartsWith(cyclePrefix) && x.EventKey != evidenceKey).ToArrayAsync(ct))
            if (!await db.NotificationFollowUps.AnyAsync(x => x.NotificationOccurrenceId == attention.Id && x.IsFinal, ct))
                db.NotificationFollowUps.Add(new NotificationFollowUp { Occurrence = attention, NotificationOccurrenceId = attention.Id,
                    State = open ? "Reassigned" : "RequirementResolved", OccurredAt = occurredAt, EvidenceKey = evidenceKey,
                    EvidenceEventId = evidence?.PublicId, IsFinal = true });
        json[CheckpointKey] = JsonSerializer.SerializeToNode(state);
        coordinator.ResultJson = json.ToJsonString();
        await db.SaveChangesAsync(ct);
    }
}
