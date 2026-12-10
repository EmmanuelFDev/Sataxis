using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public static class WorkerDispatchModes
{
    public const string Manual = "Manual";
    public const string AutomaticAfterApproval = "AutomaticAfterApproval";
    public const string Immediate = "Immediate";

    public static readonly string[] Configurable =
    {
        Manual,
        AutomaticAfterApproval
    };
}
