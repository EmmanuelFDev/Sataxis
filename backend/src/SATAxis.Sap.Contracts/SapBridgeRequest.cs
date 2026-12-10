using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapBridgeRequest
{
    [DataMember(IsRequired = true)] public int ProtocolVersion { get; set; } = SapBridgeProtocol.Version;
    [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
    [DataMember(IsRequired = true)] public string Operation { get; set; } = "";
    [DataMember] public SapConnectionSettings? Connection { get; set; }
    [DataMember] public string AccountName { get; set; } = "";
    [DataMember] public int Limit { get; set; } = 20;
    [DataMember(EmitDefaultValue = false)] public SapRoleAssignment[]? ExpectedRoles { get; set; }
    [DataMember(EmitDefaultValue = false)] public SapRoleAssignment[]? ProposedRoles { get; set; }
    [DataMember(EmitDefaultValue = false)] public string? ExpectedCompositionFingerprint { get; set; }
}
