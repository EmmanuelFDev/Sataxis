using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConnectorOperationsDefinition([property: JsonRequired] ConnectorOperationDefinition[] Operations)
{
    public static ConnectorOperationsDefinition From(PutConnectorOperationsRequest value) =>
        new(value.Operations.Select(ConnectorOperationDefinition.From).ToArray());

    public PutConnectorOperationsRequest ToRequest(byte[] rowVersion, string? reason) => new()
    {
        RowVersion = rowVersion.ToArray(), Reason = reason,
        Operations = Operations.Select(operation => operation.ToRequest()).ToArray()
    };
}
