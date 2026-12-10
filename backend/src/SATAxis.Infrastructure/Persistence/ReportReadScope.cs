namespace SATAxis.Infrastructure.Persistence;

// Un corte conserva también el instante con que se evalúan las vigencias.
// Los servicios canónicos conservan su reloj habitual fuera de este ámbito.
internal sealed class ReportReadScope : IDisposable
{
    private static readonly AsyncLocal<ReportReadScope?> Current = new();
    private readonly ReportReadScope? _previous;
    private readonly DateTimeOffset _instant;
    internal static DateTimeOffset? EffectiveAt => Current.Value?._instant;
    internal static bool IsActive => Current.Value is not null;

    internal ReportReadScope()
    {
        _previous = Current.Value;
        _instant = _previous?._instant ?? DateTimeOffset.UtcNow;
        Current.Value = this;
    }

    public void Dispose() => Current.Value = _previous;
}
