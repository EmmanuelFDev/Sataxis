namespace SATAxis.Sap.Contracts;

/// <summary>Procedencia de una fila C observada, con la vigencia exacta de su padre.</summary>
public sealed class SapRoleInheritanceEvidence
{
    public string RoleName { get; set; } = "";
    public string CompositeRoleName { get; set; } = "";
    public string ValidFrom { get; set; } = "";
    public string ValidTo { get; set; } = "";
}
