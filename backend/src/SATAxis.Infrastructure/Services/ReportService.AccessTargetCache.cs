namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Datos inmutables del mismo Snapshot, nunca compartidos entre consultas.
    // Una entrada demasiado grande se usa en su ventana sin retenerla en caché.
    private sealed class ReportAccessTargetCache(long capacityBytes = 16L * 1024 * 1024)
    {
        private readonly Dictionary<ReportAccessKey, ReportAccessTarget> _entries = [];
        private readonly Queue<ReportAccessKey> _insertionOrder = new();
        private long _chargedBytes;

        internal ReportAccessTarget? Find(ReportAccessKey key) => _entries.GetValueOrDefault(key);

        internal void Add(ReportAccessTarget target)
        {
            var charge = 256L + 2L * target.Name.Length;
            if (charge > capacityBytes || _entries.ContainsKey(target.Key)) return;
            while (_chargedBytes + charge > capacityBytes && _insertionOrder.TryDequeue(out var oldest))
            {
                _chargedBytes -= 256L + 2L * _entries[oldest].Name.Length;
                _entries.Remove(oldest);
            }
            _entries.Add(target.Key, target);
            _insertionOrder.Enqueue(target.Key);
            _chargedBytes += charge;
        }
    }
}
