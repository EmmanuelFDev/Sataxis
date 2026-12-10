namespace SATAxis.Application.TestData;

public sealed record TestDataSetDefinition(
    string Identifier,
    string Name,
    string Description,
    bool IsDefault,
    int ScenarioRevision,
    TestDataSetExpectedCounts ExpectedCounts
);
