using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

/// <summary>Cambios de destino u origen invalidan su identidad aunque luego se vuelva al valor anterior.</summary>
internal static class AccountSourceRevisionPersistence
{
    internal static async Task ApplyAsync(SataxisDbContext db, CancellationToken ct)
    {
        var autoDetectChanges = db.ChangeTracker.AutoDetectChangesEnabled;
        if (autoDetectChanges) db.ChangeTracker.DetectChanges();
        try
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            await ApplyDetectedChangesAsync(db, ct);
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = autoDetectChanges; }
    }

    private static async Task ApplyDetectedChangesAsync(SataxisDbContext db, CancellationToken ct)
    {
        var affected = db.ChangeTracker.Entries<TechnicalConnection>()
            .Where(x => x.State == EntityState.Modified && (x.Property(p => p.ConfigurationJson).IsModified
                || x.Property(p => p.Type).IsModified || x.Property(p => p.TechnicalPlatformId).IsModified))
            .Select(x => x.Entity.Id).ToHashSet();
        foreach (var parameter in db.ChangeTracker.Entries<TechnicalConnectionParameter>())
        {
            if (parameter.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (!AccountIdentitySourceConfiguration.CouldAffectIdentity(parameter.Entity.Key)
                && !AccountIdentitySourceConfiguration.CouldAffectIdentity(parameter.Property(x => x.Key).OriginalValue)) continue;
            affected.Add(parameter.Entity.TechnicalConnectionId);
            if (parameter.State != EntityState.Added) affected.Add(parameter.Property(x => x.TechnicalConnectionId).OriginalValue);
        }
        if (affected.Count == 0
            && !db.ChangeTracker.Entries<Connector>().Any(x => x.State is EntityState.Added or EntityState.Modified)
            && !db.ChangeTracker.Entries<TechnicalConnection>().Any(x => x.State is EntityState.Added or EntityState.Modified)) return;
        var required = affected.Concat(db.ChangeTracker.Entries<Connector>()
            .Where(x => x.State == EntityState.Modified).Select(x => x.Entity.TechnicalConnectionId)).Where(x => x > 0).ToHashSet();
        if (required.Count > 0)
        {
            await db.TechnicalConnections.IgnoreQueryFilters().Where(x => required.Contains(x.Id)).LoadAsync(ct);
            await db.TechnicalConnectionParameters.IgnoreQueryFilters().Where(x => required.Contains(x.TechnicalConnectionId)).LoadAsync(ct);
        }
        // Identificación por Conector y modo: no invalidar todos los que comparten Conexión.
        if (affected.Count > 0)
            await db.Connectors.IgnoreQueryFilters().Where(x => affected.Contains(x.TechnicalConnectionId)).LoadAsync(ct);
        var connections = db.ChangeTracker.Entries<TechnicalConnection>().Where(x => x.Entity.Id > 0)
            .ToDictionary(x => x.Entity.Id);
        var parameters = db.ChangeTracker.Entries<TechnicalConnectionParameter>().ToArray();
        foreach (var entry in connections.Values)
        {
            if (entry.State == EntityState.Added)
            { if (entry.Entity.AccountSourceRevision == Guid.Empty) entry.Entity.AccountSourceRevision = Guid.NewGuid(); continue; }
            var old = ConnectionConfig(db, entry, parameters, previous: true);
            var current = ConnectionConfig(db, entry, parameters, previous: false);
            var changed = entry.Entity.Type != entry.Property(x => x.Type).OriginalValue
                || entry.Entity.TechnicalPlatformId != entry.Property(x => x.TechnicalPlatformId).OriginalValue
                || Projection(old, entry.Property(x => x.Type).OriginalValue, false) != Projection(current, entry.Entity.Type, false);
            entry.Entity.AccountSourceRevision = changed ? Guid.NewGuid() : entry.Property(x => x.AccountSourceRevision).OriginalValue;
            entry.Property(x => x.AccountSourceRevision).IsModified = changed;
        }
        foreach (var entry in db.ChangeTracker.Entries<Connector>())
        {
            if (entry.State == EntityState.Added)
            { if (entry.Entity.AccountSourceRevision == Guid.Empty) entry.Entity.AccountSourceRevision = Guid.NewGuid(); continue; }
            if (!connections.TryGetValue(entry.Entity.TechnicalConnectionId, out var connection)) continue;
            var type = connection.Entity.Type;
            var oldType = connection.Property(x => x.Type).OriginalValue;
            var old = AccountIdentitySourceConfiguration.Merge(connection.Property(x => x.ConfigurationJson).OriginalValue,
                entry.Property(x => x.OperationalConfigurationJson).OriginalValue, Parameters(db, parameters, connection.Entity.Id, true), oldType);
            var current = AccountIdentitySourceConfiguration.Merge(connection.Entity.ConfigurationJson,
                entry.Entity.OperationalConfigurationJson, Parameters(db, parameters, connection.Entity.Id, false), type);
            var changed = entry.Entity.TechnicalConnectionId != entry.Property(x => x.TechnicalConnectionId).OriginalValue
                || Projection(old, oldType, true) != Projection(current, type, true);
            entry.Entity.AccountSourceRevision = changed ? Guid.NewGuid() : entry.Property(x => x.AccountSourceRevision).OriginalValue;
            entry.Property(x => x.AccountSourceRevision).IsModified = changed;
        }
    }

    private static Dictionary<string, string> ConnectionConfig(SataxisDbContext db, EntityEntry<TechnicalConnection> connection,
        EntityEntry<TechnicalConnectionParameter>[] parameters, bool previous)
    {
        var config = AccountIdentitySourceConfiguration.Read(previous
            ? connection.Property(x => x.ConfigurationJson).OriginalValue : connection.Entity.ConfigurationJson);
        foreach (var pair in Parameters(db, parameters, connection.Entity.Id, previous)) config[pair.Key] = pair.Value;
        return config;
    }

    private static Dictionary<string, string> Parameters(SataxisDbContext db, EntityEntry<TechnicalConnectionParameter>[] entries, long id, bool previous)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (previous && entry.State == EntityState.Added || !previous && entry.State == EntityState.Deleted) continue;
            var values = previous ? entry.OriginalValues : entry.CurrentValues;
            if (values.GetValue<long>(nameof(TechnicalConnectionParameter.TechnicalConnectionId)) != id
                || values.GetValue<bool>(nameof(TechnicalConnectionParameter.IsDeleted))) continue;
            var key = values.GetValue<string>(nameof(TechnicalConnectionParameter.Key));
            if (!AccountIdentitySourceConfiguration.CouldAffectIdentity(key)) continue;
            var value = values.GetValue<string>(nameof(TechnicalConnectionParameter.Value));
            if (values.GetValue<bool>(nameof(TechnicalConnectionParameter.IsSensitive)))
            {
                if (db.ConfigurationSecrets is not null) value = db.ConfigurationSecrets.Unprotect(value);
                else if (value.StartsWith("sataxis:", StringComparison.Ordinal))
                    throw new InvalidOperationException("Falta el protector de configuración para comprobar el destino de un parámetro de identidad protegido.");
            }
            result[key] = value;
        }
        return result;
    }

    private static string Projection(IReadOnlyDictionary<string, string> config, string type, bool includeSource)
        => JsonSerializer.Serialize(AccountIdentitySourceConfiguration.Project(config, type, includeSource));
}
