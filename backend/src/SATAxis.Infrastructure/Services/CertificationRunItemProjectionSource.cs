using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal sealed record CertificationRunItemProjectionSource
{
    internal required CertificationCampaignRun Run { get; init; }

    internal IReadOnlyList<CertificationEvidenceSourceResult>? EvidenceSourceResults { get; init; }

    internal CertificationCampaign? Campaign { get; init; }

    internal required IReadOnlyList<CertificationItem> Items { get; init; }

    internal required IReadOnlyList<AccessDeviation> AccessDeviations { get; init; }

    internal required IReadOnlyList<AccessRemediationTask> AccessRemediationTasks { get; init; }

    internal required IReadOnlyDictionary<long, Person> Persons { get; init; }

    internal required IReadOnlyDictionary<long, Account> Accounts { get; init; }

    internal required IReadOnlyDictionary<long, TechnicalPlatform> TechnicalPlatforms { get; init; }

    internal required IReadOnlyDictionary<long, BusinessApplication> Applications { get; init; }

    internal required IReadOnlyDictionary<long, TechnicalRole> Roles { get; init; }

    internal required IReadOnlyDictionary<long, TechnicalPermission> Permissions { get; init; }

    internal required IReadOnlyList<CertificationHierarchyTechnicalApplication> TechnicalScopeApplications { get; init; }

    internal required IReadOnlyList<CertificationPersonResult> PersonResults { get; init; }

    internal IReadOnlyList<CertificationPersonContextSnapshot>? PersonContexts { get; init; }
}
