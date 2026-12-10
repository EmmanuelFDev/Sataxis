namespace SATAxis.Application.Configuration;

public static class TestDataQueueJobTypes
{
    public const string Load = "test-data.load";
    public const string Activate = "test-data.activate";
    public const string Deactivate = "test-data.deactivate";
    public const string Remove = "test-data.remove";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Load, Activate, Deactivate, Remove
    };
}
