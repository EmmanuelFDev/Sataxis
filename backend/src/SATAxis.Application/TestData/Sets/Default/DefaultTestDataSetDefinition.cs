namespace SATAxis.Application.TestData.Sets.Default;

public static class DefaultTestDataSetDefinition
{
    public static TestDataSetDefinition Value { get; } = new(
        TestDataSetIdentifier.Default,
        "Default (Prueba 1 - PR1)",
        "Escenario empresarial de organización, identidades y accesos de referencia. Incluye 13 cuentas reales de Active Directory: sus observaciones se consultan mediante el Conector real y las operaciones gobernadas pueden modificar sus accesos externos.",
        true,
        TestDataScenarioPolicy.ScenarioRevision,
        new(TestDataScenarioPolicy.PersonCount, TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount, TestDataScenarioPolicy.CampaignCount));
}
