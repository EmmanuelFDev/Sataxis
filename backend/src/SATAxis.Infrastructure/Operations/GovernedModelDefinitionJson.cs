using System.Text.Json;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Lectura estricta del estado aprobado, con un error de dominio en español.</summary>
internal static class GovernedModelDefinitionJson
{
    internal static TDefinition Read<TDefinition>(string json, string message, JsonSerializerOptions? options = null)
        where TDefinition : class
    {
        try
        {
            return JsonSerializer.Deserialize<TDefinition>(json, options)
                ?? throw new InvalidOperationException(message);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(message, exception);
        }
    }
}
