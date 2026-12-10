using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Contexto público capturado en la transacción del hecho inmediato. Nunca reconstruye la historia al consultar.</summary>
internal static class NotificationCatalogContext
{
    private sealed record Snapshot(int Version, NotificationContextDto Context);

    internal static JsonElement Values(SataxisDbContext db, PublicEntity entity)
        => JsonSerializer.SerializeToElement(db.Entry(entity).Properties.Where(property => NotificationCatalogChangeProjection.IsScalar(property.Metadata.Name))
            .ToDictionary(property => property.Metadata.Name, property => property.CurrentValue));

    internal static async Task<string> CaptureAsync(SataxisDbContext db, PublicEntity entity, string name,
        IReadOnlyCollection<string> operations, long? requesterId, object? beforeValues, CancellationToken ct,
        ModelChangeRequest? request = null, object? afterValues = null)
    {
        var creation = operations.Contains(ExecutionOperationTypes.Create);
        var removal = operations.Contains(ExecutionOperationTypes.Delete);
        var entityType = entity.GetType().Name;
        var snapshot = request?.Snapshot;
        if (request is not null && snapshot is null && afterValues is null)
            snapshot = await db.ModelChangeSnapshots.AsNoTracking().SingleAsync(x => x.ModelChangeRequestId == request.Id, ct);
        var useRequestSnapshots = snapshot is not null && afterValues is null;
        object? previous = creation ? null : useRequestSnapshots
            ? ParseSnapshot(snapshot!.BeforeJson) : beforeValues ?? (removal ? Values(db, entity) : null);
        object? current = removal ? null : useRequestSnapshots
            ? ParseSnapshot(snapshot!.AfterJson) : afterValues ?? Values(db, entity);
        var before = NotificationCatalogChangeProjection.Snapshot(previous, entityType);
        var after = NotificationCatalogChangeProjection.Snapshot(current, entityType);
        var names = await ChangeReferenceNames.Read(snapshot?.ChangeReferenceNamesJson ?? "{}").CaptureMissingAsync(new EfApplicationDataSession(db),
            ChangeReferenceNames.ReferencesIn(before).Concat(ChangeReferenceNames.ReferencesIn(after)), ct);
        var compare = !creation && !removal;
        IReadOnlyList<NotificationChangeDto> changes = beforeValues is null && !useRequestSnapshots && compare
            ? new NotificationChangeDto[] { new("Cambio aplicado", "No se conservó una fotografía anterior", "Se aplicó la operación indicada") }
            : NotificationCatalogChangeProjection.Compare(names, before, after,
                useKnownFieldsOnly: compare && !useRequestSnapshots && afterValues is null);
        if (compare) changes = NotificationCatalogChangeProjection.WithProtectedChanges(changes, previous, current);
        var requester = (await ReportUserPresentation.ReadAsync(db, [requesterId], [], ct: ct)).SingleOrDefault();
        var actor = requester is null ? null : new NotificationTaskActorDto(requester.Id, requester.Username, requester.PersonName)
            { AccountDisplayName = requester.AccountDisplayName };
        var operation = string.Join(", ", operations.Select(value => ModelBusinessActionCatalog.Find(entity.GetType().Name, value)?.OperationLabel)
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var context = new NotificationContextDto(operation, name,
            requester is null ? "" : ReportUserPresentation.Format(requester.Username, requester.PersonName), "", "", changes)
        {
            IsPublicEventSnapshot = true, TaskActors = new(actor, null, null),
            ChangePresentation = creation ? NotificationChangePresentations.Values
                : removal ? NotificationChangePresentations.Removal : NotificationChangePresentations.Comparison
        };
        return JsonSerializer.Serialize(new Snapshot(2, context));
    }

    internal static async Task<NotificationContextDto> ForRequestAsync(SataxisDbContext db, ModelChangeRequest request, CancellationToken ct)
    {
        var snapshot = request.Snapshot ?? await db.ModelChangeSnapshots.AsNoTracking()
            .SingleAsync(x => x.ModelChangeRequestId == request.Id, ct);
        var requester = (await ReportUserPresentation.ReadAsync(db, [request.RequestedBySysUserId], [], ct: ct)).SingleOrDefault();
        return ForRequest(request, snapshot, requester);
    }

    internal static NotificationContextDto ForRequest(ModelChangeRequest request, ModelChangeSnapshot snapshot,
        ReportUserIdentity? requester)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var changes = ReadSnapshotChanges(request, snapshot, effective: false);
        var operations = payload.RootElement.GetProperty("operationTypes").Deserialize<string[]>() ?? [];
        var operation = string.Join(", ", operations.Select(value =>
            ModelBusinessActionCatalog.Find(request.EntityType, value)?.OperationLabel));
        var actor = requester is null ? null : new NotificationTaskActorDto(requester.Id, requester.Username, requester.PersonName)
            { AccountDisplayName = requester.AccountDisplayName };
        return new NotificationContextDto(operation, payload.RootElement.GetProperty("action").GetString() ?? "",
            requester is null ? "" : ReportUserPresentation.Format(requester.Username, requester.PersonName), "", "", changes)
        {
            ResourceType = request.EntityType, IsPublicEventSnapshot = true, TaskActors = new(actor, null, null),
            ChangePresentation = request.OperationType == ExecutionOperationTypes.Create ? NotificationChangePresentations.Values
                : request.OperationType == ExecutionOperationTypes.Delete ? NotificationChangePresentations.Removal
                : NotificationChangePresentations.Comparison
        };
    }

    internal static NotificationContextDto? Read(string? json)
        => Decode(json) is { Context: { } context } ? context with { IsPublicEventSnapshot = true, ResourceType = "" } : null;

    private static Snapshot? Decode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<Snapshot>(json) is { Version: 1 or 2, Context: not null } snapshot ? snapshot : null; }
        catch (JsonException) { return null; }
    }

    internal static async Task<NotificationContextDto?> ReadAppliedAsync(SataxisDbContext db, NotificationOccurrence source,
        CancellationToken ct)
    {
        var captured = Decode(source.ContextJson);
        if (captured is null) return null;
        var context = captured.Context with { IsPublicEventSnapshot = true, ResourceType = "" };
        if (captured.Version != 1 || source.SourceType != CatalogModelNotice.SourceType || source.Kind != CatalogModelNotice.Kind
            || source.EventKey != CatalogModelNotice.Key(source.SourceId))
            return context;
        var request = await db.ModelChangeRequests.AsNoTracking().Include(value => value.Snapshot)
            .SingleOrDefaultAsync(value => value.PublicId == source.SourceId && value.EntityType == source.ResourceType
                && value.Status == ModelChangeRequestStatuses.Applied && !value.ExecutionQueueItemId.HasValue, ct);
        if (request?.Snapshot is not { EffectiveJson: not null } evidence) return context;
        // El resultado v1 se puede presentar de nuevo si ambas fotografías provienen de la solicitud aplicada.
        // Los avisos, entregas y datos de negocio originales permanecen como se registraron.
        try
        {
            var appliedDefinition = request.EntityType == nameof(BusinessApplication)
                && ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(
                    ParseSnapshot(request.PayloadJson) ?? default, "operationVariant")) == BusinessApplicationManagementService.ModelVariant
                && ModelChangeReviewProjection.Property(ParseSnapshot(evidence.BeforeJson) ?? default, "baseline").ValueKind == JsonValueKind.Object;
            if (!appliedDefinition && !string.Equals(evidence.AfterJson, evidence.EffectiveJson, StringComparison.Ordinal))
                return context;
            var changes = ReadSnapshotChanges(request, evidence, effective: true);
            return context with { Changes = changes };
        }
        catch (JsonException) { return context; }
    }

    internal static IReadOnlyList<NotificationChangeDto> ReadSnapshotChanges(ModelChangeRequest request,
        ModelChangeSnapshot snapshot, bool effective)
    {
        var previous = request.OperationType == ExecutionOperationTypes.Create ? null : ParseSnapshot(snapshot.BeforeJson);
        var current = request.OperationType == ExecutionOperationTypes.Delete
            ? null : ParseSnapshot(effective ? snapshot.EffectiveJson : snapshot.AfterJson);
        var before = NotificationCatalogChangeProjection.Snapshot(previous, request.EntityType);
        var after = NotificationCatalogChangeProjection.Snapshot(current, request.EntityType);
        var changes = NotificationCatalogChangeProjection.Compare(ChangeReferenceNames.Read(snapshot.ChangeReferenceNamesJson), before, after);
        return NotificationCatalogChangeProjection.WithProtectedChanges(changes, previous, current);
    }

    private static JsonElement? ParseSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
