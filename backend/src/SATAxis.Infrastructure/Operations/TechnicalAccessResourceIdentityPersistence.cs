using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class TechnicalAccessResourceIdentityPersistence
{
    public static async Task PersistAsync(
        SataxisDbContext db,
        TechnicalAccessResource resource,
        string externalReference,
        string externalReferenceType,
        string? resourcePath,
        CancellationToken cancellationToken = default)
    {
        var entry = db.Entry(resource);
        if (HasObservedIdentity(entry.CurrentValues, externalReference, externalReferenceType, resourcePath))
            return;

        var definition = entry.CurrentValues.Clone();
        var originalValues = entry.OriginalValues.Clone();
        var originalState = entry.State;
        var modifiedProperties = entry.Properties.Where(property => property.IsModified)
            .Select(property => property.Metadata.Name).ToHashSet(StringComparer.Ordinal);
        resource.ResolvedExternalReference = externalReference;
        resource.ResolvedExternalReferenceType = externalReferenceType;
        resource.ResolvedResourcePath = resourcePath;
        try
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception) when (
                exception.Entries.Count == 1 && ReferenceEquals(exception.Entries[0].Entity, resource))
            {
                var persisted = await entry.GetDatabaseValuesAsync(cancellationToken);
                // Sólo aceptar que otra ejecución haya guardado la misma observación.
                // No pisar bajas, cambios de configuración ni otra identidad externa.
                if (persisted is null
                    || !HasObservedIdentity(persisted, externalReference, externalReferenceType, resourcePath)
                    || definition.Properties.Any(property => !IsObservationMetadata(property.Name)
                        && property.Name != nameof(TechnicalAccessResource.RowVersion)
                        && !Equals(definition[property], persisted[property])))
                    throw;

                entry.CurrentValues.SetValues(persisted);
                entry.OriginalValues.SetValues(persisted);
                entry.State = EntityState.Unchanged;
                // SaveChanges revierte su lote al fallar: conservar otras escrituras pendientes.
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch
        {
            // Recuperar sólo esta observación fallida, también su auditoría y versión.
            // No limpiar el contexto ni descartar borradores que ya existían al entrar.
            entry.CurrentValues.SetValues(definition);
            entry.State = originalState;
            entry.OriginalValues.SetValues(originalValues);
            foreach (var property in entry.Properties)
                property.IsModified = modifiedProperties.Contains(property.Metadata.Name);
            throw;
        }
    }

    private static bool HasObservedIdentity(PropertyValues values, string reference, string type, string? path)
        => string.Equals(values.GetValue<string>(nameof(TechnicalAccessResource.ResolvedExternalReference)), reference, StringComparison.Ordinal)
           && string.Equals(values.GetValue<string>(nameof(TechnicalAccessResource.ResolvedExternalReferenceType)), type, StringComparison.Ordinal)
           && string.Equals(values.GetValue<string?>(nameof(TechnicalAccessResource.ResolvedResourcePath)), path, StringComparison.Ordinal);

    internal static bool IsObservationMetadata(string name)
        => name is nameof(TechnicalAccessResource.ResolvedExternalReference)
            or nameof(TechnicalAccessResource.ResolvedExternalReferenceType)
            or nameof(TechnicalAccessResource.ResolvedResourcePath)
            or nameof(TechnicalAccessResource.UpdatedAt)
            or nameof(TechnicalAccessResource.UpdatedBySysUserId);
}
