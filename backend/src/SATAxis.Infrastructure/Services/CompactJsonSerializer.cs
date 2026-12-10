using System.Text.Json;

namespace SATAxis.Infrastructure.Services;

internal static class CompactJsonSerializer
{
    public static string Serialize(
        object? value
    )
    {
        return JsonSerializer.Serialize(
            value,
            new JsonSerializerOptions
            {
                WriteIndented = false
            }
        );
    }
}
