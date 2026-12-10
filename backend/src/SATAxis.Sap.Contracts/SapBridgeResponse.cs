using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapBridgeResponse
{
    [DataMember(IsRequired = true)] public int ProtocolVersion { get; set; } = SapBridgeProtocol.Version;
    [DataMember(IsRequired = true)] public string RequestId { get; set; } = "";
    [DataMember(IsRequired = true)] public string Operation { get; set; } = "";
    [DataMember(IsRequired = true)] public bool Success { get; set; }
    [DataMember(IsRequired = true)] public string ErrorCode { get; set; } = "";
    [DataMember] public string Message { get; set; } = "";
    [DataMember(EmitDefaultValue = false)] public SapFailureDiagnostic? Diagnostic { get; set; }
    [DataMember] public string TechnicalErrorType { get; set; } = "";
    [DataMember] public bool NcoLoaded { get; set; }
    [DataMember] public string NcoVersion { get; set; } = "";
    [DataMember] public bool ConnectionVerified { get; set; }
    [DataMember] public string AccountName { get; set; } = "";
    [DataMember] public bool MutationPossible { get; set; }
    [DataMember] public SapRoleAssignment[] Roles { get; set; } = new SapRoleAssignment[0];
    [DataMember] public SapAccountRoles[] Accounts { get; set; } = new SapAccountRoles[0];
    [DataMember(EmitDefaultValue = false)] public string[]? AccountNames { get; set; }
    [DataMember] public bool AccountInventoryComplete { get; set; }
    [DataMember(EmitDefaultValue = false)] public string[]? RoleNames { get; set; }
    [DataMember] public bool RoleCatalogComplete { get; set; }
    [DataMember(EmitDefaultValue = false)] public string[]? CompositeRoleNames { get; set; }
    [DataMember(EmitDefaultValue = false)] public SapRoleComposition[]? RoleCompositions { get; set; }
    [DataMember] public bool RoleCompositionComplete { get; set; }
    [DataMember(EmitDefaultValue = false)] public SapRoleAssignmentOrigin[]? AssignmentOrigins { get; set; }
    [DataMember] public bool AssignmentOriginsComplete { get; set; }
    [DataMember] public SapReturnMessage[] Returns { get; set; } = new SapReturnMessage[0];
    [DataMember(EmitDefaultValue = false)] public SapCompatibilityReport? Compatibility { get; set; }
}
