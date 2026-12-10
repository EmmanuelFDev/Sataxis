using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAccessPolicyExceptionRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar la justificación de la excepción.")]
    public string Justification { get; set; } = string.Empty;

    [JsonRequired]
    public DateTimeOffset ExpiresAt { get; set; }
}
