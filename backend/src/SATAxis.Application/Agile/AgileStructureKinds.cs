using SATAxis.Application.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public static class AgileStructureKinds
{
    public const string Tribe = "Tribe";
    public const string Squad = "Squad";
    public const string Chapter = "Chapter";
    public const string Guild = "Guild";

    public static readonly IReadOnlyList<string> All = new[] { Tribe, Squad, Chapter, Guild };

    public static int HierarchyOrder(string kind) => kind switch
    {
        Tribe => 0,
        Squad => 1,
        Chapter => 2,
        Guild => 3,
        _ => int.MaxValue
    };

    public static string Normalize(
        string? value
    )
    {
        var text = (value ?? string.Empty).Trim();
        return All.FirstOrDefault(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException("El tipo de estructura Agile no es válido.");
    }
}
