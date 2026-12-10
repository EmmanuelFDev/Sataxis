using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapRoleAssignment
{
    [DataMember(IsRequired = true)] public string RoleName { get; set; } = "";
    // Formato canónico yyyyMMdd; 00000000 y 99991231 conservan su semántica externa.
    [DataMember(IsRequired = true)] public string ValidFrom { get; set; } = "";
    [DataMember(IsRequired = true)] public string ValidTo { get; set; } = "";
    // ORG_FLAG literal: conservar el origen sin atribuirlo automáticamente a una asignación directa.
    [DataMember(IsRequired = true)] public string OriginFlag { get; set; } = "";
}
