namespace SATAxis.Application.Abstractions;

/// <summary>Control administrativo de una exportación, distinto de un fallo técnico.</summary>
public sealed class ReportExportControlException(string message, bool cancelled) : Exception(message)
{
    public bool Cancelled { get; } = cancelled;
}
