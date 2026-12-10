namespace SATAxis.Application.Common;

public sealed record BlockingOperation(Guid Id, string Kind, string Phase);

/// <summary>Una edición no puede aplicarse sobre la versión o el estado que leyó el cliente.</summary>
public sealed class ResourceVersionConflictException : InvalidOperationException
{
    public string ConflictCause { get; }
    [System.Text.Json.Serialization.JsonIgnore]
    public BlockingOperation? Blocker { get; }

    public ResourceVersionConflictException(string message, string conflictCause = "StateConflict",
        BlockingOperation? blocker = null) : base(message)
    {
        ConflictCause = conflictCause;
        Blocker = blocker;
    }
}
