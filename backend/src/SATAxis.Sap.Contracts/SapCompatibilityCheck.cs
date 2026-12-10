using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapCompatibilityCheck
{
    [DataMember(IsRequired = true)] public string Id { get; set; } = "";
    [DataMember(IsRequired = true)] public bool Passed { get; set; }
    [DataMember] public string Message { get; set; } = "";
    [DataMember] public string ErrorCode { get; set; } = "";
    [DataMember] public string TechnicalErrorType { get; set; } = "";
}
