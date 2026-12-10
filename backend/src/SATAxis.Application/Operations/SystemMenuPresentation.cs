using System.Text.Json;

namespace SATAxis.Application.Operations;

public static class SystemMenuPresentation
{
    private static readonly IReadOnlyDictionary<string, string> Labels = Read();
    public static string Label(string key) => Labels.GetValueOrDefault(key) ?? "Área " + key;

    private static IReadOnlyDictionary<string, string> Read()
    {
        using var stream = typeof(SystemMenuPresentation).Assembly.GetManifestResourceStream("SATAxis.SystemMenuLabels.json")
            ?? throw new InvalidOperationException("No se encontró el catálogo de áreas del Sistema.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("El catálogo de áreas del Sistema está vacío.");
    }
}
