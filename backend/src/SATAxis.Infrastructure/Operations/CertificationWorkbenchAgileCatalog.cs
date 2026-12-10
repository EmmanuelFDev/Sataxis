namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchAgileCatalog(
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Tribes,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Squads,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Chapters,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Guilds
);
