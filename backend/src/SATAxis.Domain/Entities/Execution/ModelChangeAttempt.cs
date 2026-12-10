namespace SATAxis.Domain.Entities;

/// <summary>Historial de aplicación. Un intento fallido conserva las decisiones de su solicitud.</summary>
public sealed class ModelChangeAttempt
{
    public long ModelChangeRequestId { get; set; }
    public int Number { get; set; }
    public long ActorSysUserId { get; set; }
    public string Executor { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Result { get; set; }
    public string? FailureCode { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
