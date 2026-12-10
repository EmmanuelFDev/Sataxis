namespace SATAxis.Application.Certification;

public sealed class CertificationPdfControlException(string message, bool cancelled) : Exception(message)
{
    public bool Cancelled { get; } = cancelled;
}
