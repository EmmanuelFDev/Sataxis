namespace SATAxis.Application.Operations;

// Contexto interno obtenido de la reserva vigente; nunca se acepta desde el cuerpo HTTP.
public sealed record ExecutionQueueEvidenceContext(
    long InternalQueueItemId,
    Guid QueueItemId,
    int Attempt,
    string CorrelationId
);
