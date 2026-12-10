namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Claves resueltas dentro de una sola lectura Snapshot. No conserva grafos,
/// nombres ni entidades y nunca crece con el total de Personas del reporte.
/// </summary>
internal sealed class ReportRoleExpansionCache(long capacityBytes = 8L * 1024 * 1024)
{
    private readonly Dictionary<long, (bool IsRole, long Id)[]> _entries = [];
    private readonly Queue<long> _insertionOrder = new();
    internal long ChargedBytes { get; private set; }

    internal IReadOnlyList<(bool IsRole, long Id)>? Find(long roleId)
        => _entries.GetValueOrDefault(roleId);

    internal void Add(long roleId, IReadOnlyCollection<(bool IsRole, long Id)> targets)
    {
        // Cargo conservador para arrays de tuplas, diccionario y cola. No es
        // una medición del pico total del proceso, que se captura por separado.
        var charge = 256L + 32L * targets.Count;
        if (charge > capacityBytes || _entries.ContainsKey(roleId)) return;
        while (ChargedBytes + charge > capacityBytes && _insertionOrder.TryDequeue(out var oldest))
        {
            var previous = _entries[oldest];
            ChargedBytes -= 256L + 32L * previous.Length;
            _entries.Remove(oldest);
        }
        _entries.Add(roleId, targets.ToArray());
        _insertionOrder.Enqueue(roleId);
        ChargedBytes += charge;
    }
}
