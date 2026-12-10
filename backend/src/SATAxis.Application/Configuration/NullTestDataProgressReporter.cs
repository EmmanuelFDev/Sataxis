namespace SATAxis.Application.Configuration;

public sealed class NullTestDataProgressReporter : ITestDataProgressReporter
{
    public static NullTestDataProgressReporter Instance { get; } = new();
    private NullTestDataProgressReporter() { }
    public Task ReportAsync(
        TestDataProgressUpdate update,
        CancellationToken cancellationToken = default
    )
    {
        return Task.CompletedTask;
    }
    public Task CheckpointAsync(
        CancellationToken cancellationToken = default
    )
    {
        return Task.CompletedTask;
    }
}
