namespace SATAxis.Application.Notifications;

/// <summary>Correlación del origen para avisos técnicos producidos dentro del trabajo.</summary>
public sealed class NotificationExecutionScope : IDisposable
{
    private static readonly AsyncLocal<Guid?> Execution = new();
    private readonly Guid? previous = Execution.Value;
    public static Guid? ExecutionId => Execution.Value;
    public NotificationExecutionScope(Guid executionId) => Execution.Value = executionId;
    public void Dispose() => Execution.Value = previous;
}
