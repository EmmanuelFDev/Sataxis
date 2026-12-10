namespace SATAxis.Application.TestData.Sets.Pr2;

public static class Pr2TestDataSetDefinition
{
    public const string Identifier = "PR2";

    public static TestDataSetDefinition Value { get; } = new(
        Identifier,
        "Prueba 2 - PR2",
        "Copia de Default/PR1 con referencias PR2 y destinos propios en AD, SQL y SAP. La preparación física copia el estado actual de PR1, incluidos sus desvíos. Las observaciones se obtienen mediante los Conectores reales.",
        false,
        TestDataScenarioPolicy.ScenarioRevision,
        new(TestDataScenarioPolicy.PersonCount, TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount, TestDataScenarioPolicy.CampaignCount));
}
