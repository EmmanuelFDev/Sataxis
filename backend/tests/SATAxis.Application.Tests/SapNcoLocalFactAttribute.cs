namespace SATAxis.Application.Tests;

public sealed class SapNcoLocalFactAttribute : FactAttribute
{
    public SapNcoLocalFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SATAXIS_SAP_TEST_NCO_DIRECTORY")))
            Skip = "Requiere indicar expresamente SATAXIS_SAP_TEST_NCO_DIRECTORY y compilar el auxiliar con ese paquete oficial.";
    }
}
