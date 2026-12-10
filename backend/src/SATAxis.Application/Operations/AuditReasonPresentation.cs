namespace SATAxis.Application.Operations;

/// <summary>Procedencia pública del Motivo de un evento, sin datos internos de aprobación.</summary>
public sealed record AuditReasonPresentation(
    string Origin,
    string? Initiator,
    string? Author,
    Guid? OriginTaskId);
