namespace SATAxis.Application.Access;

public sealed record TechnicalAccessRevocationDecision(
    bool PhysicalRevokeRequired,
    int OtherActiveJustificationCount,
    IReadOnlyList<string> OtherActiveSourceNames
);
