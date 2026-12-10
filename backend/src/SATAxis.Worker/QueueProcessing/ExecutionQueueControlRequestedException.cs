using System.Text.Json;
using SATAxis.Application.Abstractions;

namespace SATAxis.Worker.QueueProcessing;

public sealed class ExecutionQueueControlRequestedException : Exception
{
    public ExecutionQueueControlRequestedException(
        string? message,
        bool cancelled
    )
        : base(string.IsNullOrWhiteSpace(message) ? (cancelled ? "Cancelación solicitada." : "Pausa solicitada.") : message)
    {
        Cancelled = cancelled;
    }

    public bool Cancelled { get; }
}
