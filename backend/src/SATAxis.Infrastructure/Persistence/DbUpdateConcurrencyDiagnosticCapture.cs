using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.Abstractions;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>
/// Conserva evidencia segura y acotada de un conflicto optimista antes de que
/// el rollback limpie el ChangeTracker. Sólo registra identidad de persistencia
/// y tokens de concurrencia; nunca copia valores funcionales completos.
/// </summary>
internal static class DbUpdateConcurrencyDiagnosticCapture
{
    internal static async Task CaptureAndAttachAsync(
        DbUpdateConcurrencyException exception,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (PersistenceConcurrencyDiagnostic.TryRead(exception, out _)) return;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        var entries = new List<PersistenceConcurrencyDiagnostic.Entry>(Math.Min(exception.Entries.Count, 16));
        foreach (var entityEntry in exception.Entries.Take(16))
        {
            PropertyValues? databaseValues = null;
            var databaseState = "No disponible";
            try
            {
                databaseValues = await entityEntry.GetDatabaseValuesAsync(deadline.Token);
                databaseState = databaseValues is null ? "Fila eliminada" : "Fila presente";
            }
            catch (Exception databaseReadFailure)
            {
                databaseState = $"No disponible ({databaseReadFailure.GetType().Name})";
            }

            entries.Add(BuildEntry(entityEntry, databaseValues, databaseState));
        }

        PersistenceConcurrencyDiagnostic.Attach(
            exception,
            new PersistenceConcurrencyDiagnostic(entries,
                PersistenceConcurrencyPhase.Current?.Name ?? "Persistencia interna",
                PersistenceConcurrencyPhase.Current?.ExternalMutationStarted));
    }

    private static PersistenceConcurrencyDiagnostic.Entry BuildEntry(
        EntityEntry entityEntry,
        PropertyValues? databaseValues,
        string databaseState
    )
    {
        var metadata = entityEntry.Metadata;
        var primaryKeyProperties = metadata.FindPrimaryKey()?.Properties ?? [];
        var concurrencyProperties = metadata.GetProperties()
            .Where(property => property.IsConcurrencyToken)
            .ToArray();
        var tableName = metadata.GetTableName() ?? metadata.ClrType.Name;
        var schema = metadata.GetSchema();

        return new PersistenceConcurrencyDiagnostic.Entry(
            metadata.ClrType.Name,
            string.IsNullOrWhiteSpace(schema) ? tableName : $"{schema}.{tableName}",
            entityEntry.State.ToString(),
            ReadValues(entityEntry.CurrentValues, primaryKeyProperties),
            ReadValues(entityEntry.OriginalValues, concurrencyProperties),
            ReadValues(entityEntry.CurrentValues, concurrencyProperties),
            ReadValues(databaseValues, concurrencyProperties),
            databaseState);
    }

    private static IReadOnlyDictionary<string, string> ReadValues(
        PropertyValues? values,
        IReadOnlyList<IProperty> properties
    )
    {
        if (values is null || properties.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return properties.ToDictionary(
            property => property.Name,
            property => FormatValue(values[property]),
            StringComparer.Ordinal);
    }

    private static string FormatValue(
        object? value
    )
    {
        var formatted = value switch
        {
            null => "null",
            byte[] bytes => $"0x{Convert.ToHexString(bytes)}",
            Guid guid => guid.ToString("D"),
            DateTimeOffset timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
            DateTime timestamp => timestamp.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

        return formatted.Length <= 200 ? formatted : formatted[..200] + "…";
    }
}
