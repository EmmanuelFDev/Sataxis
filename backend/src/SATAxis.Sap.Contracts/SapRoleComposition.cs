using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

/// <summary>Relación de catálogo AGR_AGRS; no representa una asignación a un usuario.</summary>
[DataContract]
public sealed class SapRoleComposition
{
    [DataMember(IsRequired = true)] public string CompositeRoleName { get; set; } = "";
    [DataMember(IsRequired = true)] public string ChildRoleName { get; set; } = "";
}
