using System.ComponentModel.DataAnnotations;
using SATAxis.Application.TestData;

namespace SATAxis.Infrastructure.TestData;

public sealed class TestDataSetCatalog
{
    private readonly IReadOnlyDictionary<string, ITestDataSet> _sets;

    public TestDataSetCatalog(IEnumerable<ITestDataSet> sets)
    {
        var entries = sets.ToArray();
        if (entries.Count(set => set.Definition.IsDefault) != 1)
            throw new ValidationException("Debe registrarse exactamente un set default de datos de prueba.");
        var indexed = new Dictionary<string, ITestDataSet>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in entries)
        {
            var definition = set.Definition;
            if (string.IsNullOrWhiteSpace(definition.Identifier) || string.IsNullOrWhiteSpace(definition.Name)
                || definition.ScenarioRevision <= 0)
                throw new ValidationException("Cada set debe tener identificador, nombre y revisión válidos.");
            var identifier = TestDataSetIdentifier.Normalize(definition.Identifier);
            if (!string.Equals(identifier, definition.Identifier, StringComparison.Ordinal)
                || TestDataSetIdentifier.Equals(identifier, TestDataSetIdentifier.Default) != definition.IsDefault)
                throw new ValidationException("El identificador default está reservado al set predeterminado; los identificadores no pueden tener espacios exteriores.");
            if (!indexed.TryAdd(identifier, set))
                throw new ValidationException($"El identificador de set «{identifier}» está registrado más de una vez.");
            var expected = definition.ExpectedCounts;
            if (expected.People < 0 || expected.TechnicalPlatforms < 0 || expected.BusinessApplications < 0 || expected.Campaigns < 0)
                throw new ValidationException($"Las cantidades esperadas del set «{identifier}» no pueden ser negativas.");
        }
        _sets = indexed;
        Definitions = Array.AsReadOnly(entries.Select(set => set.Definition)
            .OrderByDescending(definition => definition.IsDefault).ThenBy(definition => definition.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public IReadOnlyList<TestDataSetDefinition> Definitions { get; }

    public ITestDataSet Resolve(string? identifier)
    {
        var canonical = TestDataSetIdentifier.Normalize(identifier);
        return _sets.TryGetValue(canonical, out var set) ? set
            : throw new ValidationException($"No existe un set de datos de prueba registrado con el identificador «{canonical}».");
    }
}
