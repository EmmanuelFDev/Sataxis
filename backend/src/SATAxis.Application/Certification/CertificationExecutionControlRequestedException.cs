namespace SATAxis.Application.Certification;

public sealed class CertificationExecutionControlRequestedException(string message, bool cancelled) : Exception(message)
{
    public bool Cancelled { get; } = cancelled;
}
