namespace SATAxis.Sap.Contracts;

/// <summary>Forma de un parámetro/campo RFC, sin valores de negocio ni dependencia de NCo.</summary>
public sealed class SapRfcFieldDescription
{
    public string Path { get; set; } = "";
    public string DataType { get; set; } = "";
    public int Length { get; set; }
    public string Direction { get; set; } = "";
}
