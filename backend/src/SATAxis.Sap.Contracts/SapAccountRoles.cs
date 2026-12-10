using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapAccountRoles
{
    [DataMember(IsRequired = true)] public string AccountName { get; set; } = "";
    [DataMember(IsRequired = true)] public SapRoleAssignment[] Roles { get; set; } = new SapRoleAssignment[0];
}
