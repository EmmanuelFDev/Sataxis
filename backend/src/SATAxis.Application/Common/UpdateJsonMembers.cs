using System.Text.Json;

namespace SATAxis.Application.Common;

public static class UpdateJsonMembers
{
    public static void RejectDuplicates(JsonElement value, StringComparer comparer)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(comparer);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException("La solicitud contiene propiedades duplicadas.");
                RejectDuplicates(property.Value, comparer);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RejectDuplicates(item, comparer);
    }
}
