using Xunit;

namespace SATAxis.Application.Tests;

public sealed class LargePopulationFactAttribute : FactAttribute
{
    public LargePopulationFactAttribute()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("SATAXIS_RUN_LARGE_POPULATION_TESTS"),
                "1",
                StringComparison.Ordinal))
        {
            Skip = "Requiere SATAXIS_RUN_LARGE_POPULATION_TESTS=1 para ejecutar el escenario de población grande.";
        }
    }
}
