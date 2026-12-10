using System.Text.Json;

namespace SATAxis.Application.Operations;

public static class AccountRecipientSelectionLabels
{
    private static readonly IReadOnlyDictionary<string, string> Labels = Read();
    public static string Format(string value) => Labels.GetValueOrDefault(value)
        ?? (value.Length == 0 ? "Sin origen registrado" : "Origen de selección no disponible");

    private static IReadOnlyDictionary<string, string> Read()
    {
        using var stream = typeof(AccountRecipientSelectionLabels).Assembly.GetManifestResourceStream("SATAxis.AccountRecipientSelectionLabels.json")
            ?? throw new InvalidOperationException("No se encontró el catálogo de orígenes de selección.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("El catálogo de orígenes de selección está vacío.");
    }
}
