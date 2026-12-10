using System.Text.Json;
using SATAxis.Application.Auditing;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeReviewProjection
{
    internal static AuditChangePresentation ReadAudit(AuditLog log)
    {
        var before = ParseAuditSnapshot(log.OldValuesJson);
        var after = ParseAuditSnapshot(log.NewValuesJson);
        var names = ChangeReferenceNames.Read(log.ChangeReferenceNamesJson);
        var isCreation = AuditActionCatalog.IsCreation(log.Action, log.TargetEntityType);
        var isDeletion = AuditActionCatalog.IsDeletion(log.Action);

        var target = Property(after, "target");
        if (log.TargetEntityType == nameof(PersonOrganizationalAssignment) && log.Action == ExecutionOperationTypes.Move
            && target.ValueKind == JsonValueKind.Object)
        {
            var movement = new MovementReview(
                InternalId(before, "organizationUnitPositionId"),
                InternalId(target, "organizationUnitPositionId"),
                MovementInstant(after, "effectiveAt"),
                MovementInstant(Property(after, "returning"), "validFrom"),
                IsManualReturn: false);
            return new(MovementChanges(names, movement, "Fecha efectiva del traslado"),
                NotificationChangePresentations.Comparison);
        }

        var isActionPolicy = log.TargetEntityType == nameof(ActionGovernancePolicy);
        var beforeSnapshot = NotificationCatalogChangeProjection.NormalizeAliases(AuditSnapshot(before, isActionPolicy), log.TargetEntityType);
        var afterSnapshot = NotificationCatalogChangeProjection.NormalizeAliases(AuditSnapshot(after, isActionPolicy), log.TargetEntityType);

        if (isCreation && (!AuditActionCatalog.IsGovernedRequest(log.Action) || !HasObjectProperties(beforeSnapshot)))
        {
            var created = Read(names, default, afterSnapshot, excludeSensitiveForAudit: true)
                .Where(change => change.AfterHasValue && !IsEmptyAuditValue(change.After) && !IsUnchangedDeletionFlag(change, isCreation: true))
                .Select(change => change with { Before = "Sin valor", IsNewValue = true })
                .ToArray();
            return new(created, NotificationChangePresentations.Values);
        }

        if (isDeletion)
        {
            var deletedSource = HasObjectProperties(beforeSnapshot)
                ? beforeSnapshot
                : HasObjectProperties(afterSnapshot) ? afterSnapshot : default;
            if (HasObjectProperties(deletedSource) && IsDeletionAfterPayload(beforeSnapshot, afterSnapshot))
            {
                var removed = Read(names, deletedSource, default, excludeSensitiveForAudit: true)
                    .Where(change => !IsEmptyAuditValue(change.Before) && !IsUnchangedDeletionFlag(change, isCreation: false))
                    .Select(change => change with { After = "Sin valor", AfterHasValue = false })
                    .ToArray();
                return new(removed, NotificationChangePresentations.Removal);
            }
        }

        var changes = Read(names, beforeSnapshot, afterSnapshot, excludeSensitiveForAudit: true);
        return new(changes, NotificationChangePresentations.Comparison);
    }

    internal static JsonElement UnwrapAuditSnapshot(JsonElement value, bool isActionPolicy = false)
        => AuditSnapshot(value, isActionPolicy);

    private static JsonElement AuditSnapshot(JsonElement value, bool isActionPolicy)
        => AuditSnapshotNormalizer.Normalize(value, isActionPolicy);

    internal static JsonElement ParseAuditSnapshot(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return default;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static bool HasObjectProperties(JsonElement value)
        => value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any();

    private static bool IsEmptyAuditValue(string? value)
        => string.IsNullOrWhiteSpace(value)
           || value.Trim().Equals("Sin valor", StringComparison.OrdinalIgnoreCase)
           || value.Trim().Equals("Ninguno", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnchangedDeletionFlag(NotificationChangeDto change, bool isCreation)
    {
        if (!change.Field.Equals("Eliminado", StringComparison.OrdinalIgnoreCase)) return false;
        return isCreation
            ? change.After.Equals("No", StringComparison.OrdinalIgnoreCase)
            : change.Before.Equals("No", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDeletionAfterPayload(JsonElement beforeSnapshot, JsonElement afterSnapshot)
    {
        if (!HasObjectProperties(afterSnapshot)) return true;
        if (!HasObjectProperties(beforeSnapshot)) return true;
        var meaningfulAfterProps = afterSnapshot.EnumerateObject()
            .Where(p => !Metadata.Contains(p.Name))
            .ToArray();
        if (meaningfulAfterProps.Length == 0) return true;
        if (meaningfulAfterProps.All(p => p.Name.Equals("isDeleted", StringComparison.OrdinalIgnoreCase)))
            return true;
        return meaningfulAfterProps
            .Where(p => !p.Name.Equals("isDeleted", StringComparison.OrdinalIgnoreCase))
            .All(p => Same(Property(beforeSnapshot, p.Name), p.Value));
    }
}
