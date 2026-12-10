using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

// Metadatos y grafos canónicos de lectura del workspace. No conserva decisiones
// de autorización, orígenes de Persona ni planes de ejecución; no cruza solicitudes.
internal sealed class RecipientWorkspaceAccessCatalog(SataxisDbContext db)
{
    private const int MaximumEntries = 4096;
    private const long MaximumBytes = 8 * 1024 * 1024;
    private readonly Dictionary<(bool Role, long Id), Entry> _entries = [];
    private readonly Queue<(bool Role, long Id)> _insertionOrder = [];
    private long _bytes;
    private readonly Dictionary<string, (TechnicalRoleResolution Value, long Bytes)> _resolutions = [];
    private readonly Queue<string> _resolutionOrder = [];
    private long _resolutionBytes;

    internal static bool FitsLookup(int count) => count <= MaximumEntries;

    internal sealed record Entry(long Id, Guid PublicId, string Code, string Name,
        long? ApplicationId, long? ConnectorId, long? PlatformId, string Status,
        bool ConnectorDeleted, string? ConnectorStatus, bool ActiveRole, bool LogicalContainer, bool ActivePermissionGrant)
    {
        internal long Bytes => 512L + 2L * (Code.Length + Name.Length + Status.Length
            + (ConnectorStatus?.Length ?? 0));
    }

    internal async Task PrimeAsync(IEnumerable<long> roleIds, IEnumerable<long> permissionIds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // No adelantar la lectura de un catálogo grande. En ese caso la caché
        // se llena por los contextos efectivamente consultados, con el mismo techo.
        var roles = roleIds.Distinct().Take(MaximumEntries + 1).ToArray();
        var permissions = permissionIds.Distinct().Take(MaximumEntries + 1).ToArray();
        if (!FitsLookup(roles.Length + permissions.Length)) return;
        await ReadAsync(true, roles, ct);
        await ReadAsync(false, permissions, ct);
    }

    internal async Task<IReadOnlyList<Entry>> ReadAsync(bool roles, IEnumerable<long> source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result = new List<Entry>();
        var missing = new List<long>();
        foreach (var id in source.Distinct())
        {
            if (_entries.TryGetValue((roles, id), out var entry)) result.Add(entry);
            else missing.Add(id);
        }
        foreach (var ids in missing.Chunk(256))
        {
            var query = roles
                ? db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id))
                    .Select(x => new Entry(x.Id, x.PublicId, x.Code, x.Name,
                        x.BusinessApplicationId, x.ConnectorId,
                        x.Connector == null ? null : x.Connector.TechnicalConnection.TechnicalPlatformId,
                        x.Status, x.Connector != null && x.Connector.IsDeleted,
                        x.Connector == null ? null : x.Connector.Status,
                        x.Status == "Active", x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer, false))
                : db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && ids.Contains(x.Id))
                    .Select(x => new Entry(x.Id, x.PublicId, x.Code, x.Name,
                        x.BusinessApplicationId, x.ConnectorId,
                        x.Connector!.TechnicalConnection.TechnicalPlatformId,
                        x.Status, x.Connector.IsDeleted, x.Connector.Status, false, false,
                        ApplicationConnectorAccountRecipientAccessService.ActiveEntityStatuses.Contains(x.Status)
                            && ApplicationConnectorAccountRecipientAccessService.ActiveEntityStatuses.Contains(x.Connector.Status)));
            using var budget = ReportReadBudget.Current is null ? ReportReadBudget.Begin() : null;
            var rows = await query.ToListAsync(ct);
            result.AddRange(rows);
            foreach (var entry in rows)
            {
                if (entry.Bytes > MaximumBytes) continue;
                while (_entries.Count >= MaximumEntries || _bytes + entry.Bytes > MaximumBytes)
                {
                    var oldest = _insertionOrder.Dequeue();
                    _bytes -= _entries[oldest].Bytes;
                    _entries.Remove(oldest);
                }
                _entries.Add((roles, entry.Id), entry);
                _insertionOrder.Enqueue((roles, entry.Id));
                _bytes += entry.Bytes;
            }
        }
        return result;
    }

    internal async Task<TechnicalRoleResolution> ResolveRoleGraphAsync(long[] roots, string operationType, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // El resultado canónico completo se comparte sólo dentro de esta lectura.
        // El materializador vuelve a seleccionar las raíces y destinos del contexto.
        var key = roots.Length <= MaximumEntries ? operationType + ":" + string.Join(',', roots) : null;
        if (key is not null && _resolutions.TryGetValue(key, out var cached)) return cached.Value;
        var value = await new TechnicalRoleGraphResolutionService(db).ResolveAsync(roots, operationType, ct);
        if (key is null) return value;
        var bytes = 512L + 2L * (key.Length + value.OperationType.Length + value.ResolutionFingerprint.Length)
            + 16L * value.RequestedRoleIds.Count;
        foreach (var warning in value.Warnings) bytes += 64L + 2L * warning.Length;
        foreach (var paths in value.Targets.Select(x => x.Paths).Concat(value.EffectiveCapabilities.Select(x => x.Paths)))
        {
            bytes += 256;
            foreach (var path in paths)
            {
                bytes += 128;
                foreach (var step in path) bytes += 64L + 2L * (step.RelationKindToNext?.Length ?? 0);
                if (bytes > MaximumBytes) return value;
            }
            if (bytes > MaximumBytes) return value;
        }
        if (bytes > MaximumBytes) return value;
        while (_resolutions.Count >= 16 || _resolutionBytes + bytes > MaximumBytes)
        {
            var oldest = _resolutionOrder.Dequeue();
            _resolutionBytes -= _resolutions[oldest].Bytes;
            _resolutions.Remove(oldest);
        }
        _resolutions.Add(key, (value, bytes)); _resolutionOrder.Enqueue(key); _resolutionBytes += bytes;
        return value;
    }
}
