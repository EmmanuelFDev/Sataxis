using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

/// <summary>Indicadores literales de AGR_USERS, distintos del ORG_FLAG de la BAPI.</summary>
[DataContract]
public sealed class SapRoleAssignmentOrigin
{
    [DataMember(IsRequired = true)] public string RoleName { get; set; } = "";
    [DataMember(IsRequired = true)] public string ValidFrom { get; set; } = "";
    [DataMember(IsRequired = true)] public string ValidTo { get; set; } = "";
    [DataMember(IsRequired = true)] public string OrganizationFlag { get; set; } = "";
    [DataMember(IsRequired = true)] public string CompositeFlag { get; set; } = "";
    [DataMember(IsRequired = true)] public string ExcludedFlag { get; set; } = "";
}
