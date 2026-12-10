namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueRealtimeBatchDto(
    long Cursor,
    bool HasMore,
    IReadOnlyList<ExecutionQueueItemDto> Items,
    IReadOnlyList<ExecutionQueueItemLogDto> Logs,
    IReadOnlyList<ExecutionQueueProgressUpdateDto> ProgressUpdates
)
{
    /// <summary>
    /// Operaciones que originaron el lote. Items también contiene sus ancestros,
    /// cuyo cambio es sólo operativo y nunca implica por sí mismo una composición nueva.
    /// </summary>
    public IReadOnlySet<Guid> DirectlyChangedOperationIds { get; init; } = new HashSet<Guid>();
}
