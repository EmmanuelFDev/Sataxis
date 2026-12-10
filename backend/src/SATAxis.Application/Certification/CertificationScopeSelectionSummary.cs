namespace SATAxis.Application.Certification;

public sealed record CertificationScopeSelectionSummary(
    IReadOnlyList<string> PersonPopulation,
    IReadOnlyList<string> SystemBoundary,
    bool UsesCurrentNames = false
);
