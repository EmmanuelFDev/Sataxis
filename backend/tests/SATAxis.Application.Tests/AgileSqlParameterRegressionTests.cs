using System.Text.RegularExpressions;
using Xunit;

namespace SATAxis.Application.Tests;

/// <summary>
/// Evita que un lote SQL declare nuevamente un nombre que ya llega como
/// DbParameter. SQL Server trata ambos símbolos dentro del mismo batch y
/// responde "The variable name ... has already been declared".
/// </summary>
public sealed class AgileSqlParameterRegressionTests
{
    private static readonly string Root = FindRepositoryRoot();

    [Fact]
    public void AgileCommandBatchesNeverRedeclareTheirInputParameters()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs");

        var shadowingDeclarations = Regex.Matches(
                source,
                @"DECLARE\s+@(?<name>[A-Za-z_][A-Za-z0-9_]*)\b(?<statement>[^;\r\n]*);",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Where(match => Regex.IsMatch(
                match.Groups["statement"].Value,
                @"@" + Regex.Escape(match.Groups["name"].Value) + @"\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .Select(match => match.Value)
            .ToArray();

        Assert.Empty(shadowingDeclarations);
        Assert.DoesNotContain("DECLARE @structureType", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DECLARE @structureType", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DECLARE @normalizedStructureType", source, StringComparison.Ordinal);
        Assert.Contains("DECLARE @normalizedStructureType", source, StringComparison.Ordinal);
        Assert.Contains("StructureType=@normalizedStructureType", source, StringComparison.Ordinal);
        Assert.Contains("StructureType=@normalizedStructureType", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileRuntimeSqlDoesNotReferenceTheRemovedBusinessDomainColumn()
    {
        var governanceStore = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs");
        var enterpriseService = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs");
        var demoDataService = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        Assert.DoesNotContain("BusinessDomain", governanceStore, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BusinessDomain", enterpriseService, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("(\"@domain\"", demoDataService, StringComparison.OrdinalIgnoreCase);
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
