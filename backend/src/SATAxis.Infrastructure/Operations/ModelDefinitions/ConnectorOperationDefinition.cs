using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ConnectorOperationDefinition(
    [property: JsonRequired] string OperationType,
    [property: JsonRequired] string ExecutionMode,
    [property: JsonRequired] string? CommandTemplate,
    [property: JsonRequired] int TimeoutSeconds,
    [property: JsonRequired] int MaxRetries,
    [property: JsonRequired] string IdempotencyMode,
    [property: JsonRequired] string Status)
{
    public static ConnectorOperationDefinition From(PutConnectorOperationRequest value) => new(
        value.OperationType,
        value.ExecutionMode,
        value.CommandTemplate,
        value.TimeoutSeconds,
        value.MaxRetries,
        value.IdempotencyMode,
        value.Status);

    public PutConnectorOperationRequest ToRequest() => new()
    {
        OperationType = OperationType,
        ExecutionMode = ExecutionMode,
        CommandTemplate = CommandTemplate,
        TimeoutSeconds = TimeoutSeconds,
        MaxRetries = MaxRetries,
        IdempotencyMode = IdempotencyMode,
        Status = Status
    };
}
