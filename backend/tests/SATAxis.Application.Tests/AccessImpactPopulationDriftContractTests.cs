using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessImpactPopulationDriftContractTests
{
    [Fact]
    public void WorkerResolvesEveryDerivedPopulationAtExecutionTime()
    {
        var source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing",
            "AccessImpactQueueJobHandler.cs"));

        AssertBefore(source,
            "_population.GetForPositionChangeByInternalIdAsync",
            "impact.ApplyPositionModelByInternalIdAsync");
        AssertBefore(source,
            "_population.GetForTechnicalRoleByInternalIdAsync",
            "_technicalCatalog.ApplyDeleteTechnicalRoleByInternalIdAsync");
        AssertBefore(source,
            "_population.GetForTechnicalPermissionByInternalIdAsync",
            "_technicalCatalog.ApplyDeleteTechnicalPermissionByInternalIdAsync");
        AssertBefore(source,
            "_population.GetForLaborRoleByInternalIdAsync",
            "_impact.ApplyLaborRoleModelChangeByInternalIdAsync");
        AssertBefore(source,
            "_population.GetForAgileRoleByInternalIdAsync",
            "_impact.ApplyAgileRoleChangeByInternalIdAsync");
        AssertBefore(source,
            "_population.GetForAgileStructureByInternalIdAsync",
            "_impact.ApplyAgileStructureChangeByInternalIdAsync");
        Assert.Contains(
            "ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync",
            source,
            StringComparison.Ordinal);
    }

    private static void AssertBefore(
        string source,
        string first,
        string second
    )
    {
        var firstIndex = source.IndexOf(first, StringComparison.Ordinal);
        var secondIndex = source.IndexOf(second, firstIndex + first.Length, StringComparison.Ordinal);
        Assert.True(firstIndex >= 0, $"No se encontró '{first}'.");
        Assert.True(secondIndex > firstIndex, $"'{first}' debe ejecutarse antes que '{second}'.");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "backend"))
                && Directory.Exists(Path.Combine(directory.FullName, "frontend")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
