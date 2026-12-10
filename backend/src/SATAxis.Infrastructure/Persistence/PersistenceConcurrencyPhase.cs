namespace SATAxis.Infrastructure.Persistence;

/// <summary>Identifica la fase que falló sin incluir datos del comando ni secretos.</summary>
internal sealed class PersistenceConcurrencyPhase : IDisposable
{
    private static readonly AsyncLocal<PersistenceConcurrencyPhase?> Slot = new();
    private readonly PersistenceConcurrencyPhase? _previous;
    internal PersistenceConcurrencyPhase(string name, bool? externalMutationStarted = null)
    {
        _previous = Slot.Value;
        Name = name;
        ExternalMutationStarted = externalMutationStarted;
        Slot.Value = this;
    }
    internal static PersistenceConcurrencyPhase? Current => Slot.Value;
    internal string Name { get; }
    internal bool? ExternalMutationStarted { get; }
    public void Dispose() => Slot.Value = _previous;
}
