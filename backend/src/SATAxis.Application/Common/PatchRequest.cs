using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Common;

/// <summary>Intención parcial validada; el servidor elige el contrato PUT.</summary>
[JsonConverter(typeof(PatchRequestJsonConverterFactory))]
public sealed class PatchRequest<TPut> where TPut : PutRequest
{
    public byte[] RowVersion { get; }
    public JsonElement Changes { get; }
    public string? OperationReason { get; }
    public IReadOnlyList<string> RequestedProperties { get; }

    internal PatchRequest(byte[] rowVersion, JsonElement changes, IReadOnlyList<string> requestedProperties, string? operationReason)
    {
        RowVersion = rowVersion.ToArray();
        Changes = changes.Clone();
        RequestedProperties = requestedProperties;
        OperationReason = operationReason;
    }
}
