using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public static class WorkerDispatchParameterKeys
{
    public const string TechnicalAccessChange = "WorkerDispatch.TechnicalAccessChange";
    public const string AccessModelChange = "WorkerDispatch.AccessModelChange";

    public static string ForGroup(
        string group
    )
    {
        return group switch
        {
            WorkerDispatchGroups.TechnicalAccessChange => TechnicalAccessChange,
            WorkerDispatchGroups.AccessModelChange => AccessModelChange,
            _ => throw new InvalidOperationException($"El grupo de despacho {group} no está configurado.")};
    }
}
