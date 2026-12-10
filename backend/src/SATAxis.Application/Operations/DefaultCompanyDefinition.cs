namespace SATAxis.Application.Operations;

public static class DefaultCompanyDefinition
{
    public static readonly Guid PublicId = Guid.Parse("d2f0a6a2-4f2d-4b0e-9e2f-000000000001");

    public const string Code = "DEFAULT-COMPANY";
    public const string Name = "Empresa predeterminada";
    public const string LegalName = "Empresa predeterminada";
    public const string TaxId = "00-00000000-0";
    public const string Description = "Empresa creada automáticamente durante la instalación inicial. Reemplace estos datos por la información real de la organización.";
}
