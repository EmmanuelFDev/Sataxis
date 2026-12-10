namespace SATAxis.Infrastructure.Persistence;

/// <summary>Evita fabricar eventos al cargar historia del escenario de prueba.</summary>
internal sealed class NotificationPublicationScope : IDisposable
{
    private static readonly AsyncLocal<int> Suppression = new();
    private bool disposed;
    internal static bool IsSuppressed => Suppression.Value > 0;
    internal NotificationPublicationScope() => Suppression.Value++;
    public void Dispose()
    {
        if (disposed) return;
        Suppression.Value--;
        disposed = true;
    }
}
