using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchScopeProjectionSource
{
    internal required string ScopeType { get; init; }

    internal required bool IsPersonScope { get; init; }

    internal required bool IncludeOrganizationDescendants { get; init; }

    internal required int SelectedPersonCount { get; init; }

    internal required string TribeCode { get; init; }

    internal required string SquadCode { get; init; }

    internal required string ChapterCode { get; init; }

    internal required string GuildCode { get; init; }

    internal TechnicalPlatform? TechnicalPlatform { get; init; }

    internal BusinessApplication? BusinessApplication { get; init; }

    internal OrganizationUnit? OrganizationUnit { get; init; }

    internal Position? Position { get; init; }

    internal LaborRole? LaborRole { get; init; }

    internal required IReadOnlyList<long> PersonIds { get; init; }

    internal required IReadOnlyList<Person> Persons { get; init; }

    internal required IReadOnlyList<Account> Accounts { get; init; }

    internal required IReadOnlyList<Connector> Connectors { get; init; }

    internal required IReadOnlyList<BusinessApplication> BusinessApplications { get; init; }

    internal required IReadOnlyList<TechnicalRole> Roles { get; init; }

    internal required IReadOnlyList<TechnicalPermission> Permissions { get; init; }
}
