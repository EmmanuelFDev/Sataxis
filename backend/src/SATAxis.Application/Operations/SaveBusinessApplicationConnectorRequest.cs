using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBusinessApplicationConnectorRequest(Guid ConnectorId)
{
    [MaxLength(4000)]
    public string? OperationReason { get; init; }
}
