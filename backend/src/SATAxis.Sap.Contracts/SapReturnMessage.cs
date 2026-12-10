using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapReturnMessage
{
    [DataMember(IsRequired = true)] public string Type { get; set; } = "";
    [DataMember(IsRequired = true)] public string Id { get; set; } = "";
    [DataMember(IsRequired = true)] public string Number { get; set; } = "";
    [DataMember(EmitDefaultValue = false)] public string Message { get; set; } = "";
    // No transportar MESSAGE_V1..4: pueden incluir información sensible.
}
