using Xunit;

// Los escenarios empresariales de integración crean bases EF InMemory de gran tamaño.
// Se ejecutan en serie para evitar presión de memoria, interferencia entre proveedores
// y resultados dependientes del orden del runner.
[assembly: CollectionBehavior(DisableTestParallelization = true, MaxParallelThreads = 1)]

namespace SATAxis.Application.Tests;

internal static class TestAssemblyConfiguration
{
    internal static string BuildConfiguration { get; } = System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>(typeof(TestAssemblyConfiguration).Assembly)?.Configuration
        ?? throw new InvalidOperationException("El ensamblado de pruebas no conserva su configuración de compilación.");
}
