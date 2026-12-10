namespace SATAxis.Application.TestData.Sets.Demo;

public static class DemoTestDataSetDefinition
{
    public const string Identifier = "Demo";
    public static TestDataSetDefinition Value { get; } = new(
        Identifier, "Demo",
        "Copia del escenario default con cuentas, grupos, recursos, bases SQL y OU sin el marcador de PR1. La identificación y los accesos observados requieren consulta real a los Conectores.",
        false, TestDataScenarioPolicy.ScenarioRevision,
        new(TestDataScenarioPolicy.PersonCount, TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount, TestDataScenarioPolicy.CampaignCount));
}
