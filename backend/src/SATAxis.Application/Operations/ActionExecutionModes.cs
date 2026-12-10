using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class ActionExecutionModes
{
    public const string Immediate = "Immediate";
    public const string Governed = "Governed";

    public static readonly string[] All =
    {
        Immediate,
        Governed
    };
}
