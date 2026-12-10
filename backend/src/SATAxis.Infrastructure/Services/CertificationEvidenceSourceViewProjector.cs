using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationEvidenceSourceViewProjector
{
    internal static IReadOnlyList<CertificationEvidenceSourceView> Project(
        IReadOnlyList<CertificationEvidenceSourceResult> sources,
        IReadOnlyDictionary<Guid, CertificationEvidenceCaptureCounts> capturedCounts
    )
    {
        return sources
            .Select(source => new CertificationEvidenceSourceView(
                source.ConnectorId,
                source.ConnectorCode,
                source.ConnectorName,
                source.ConnectorType,
                source.Status,
                source.RunId,
                CertificationEvidenceSourceEvaluator.IsAvailable(source),
                source.Inherited,
                source.RecordsRead,
                source.RecordsNormalized,
                source.ErrorCount,
                source.WarningCount,
                source.CapturedAt,
                source.Message,
                source.IdentityCount > 0
                    ? source.IdentityCount
                    : source.RunId.HasValue
                        ? capturedCounts.GetValueOrDefault(source.RunId.Value)?.IdentityCount ?? 0
                        : 0,
                source.AccountCount > 0
                    ? source.AccountCount
                    : source.RunId.HasValue
                        ? capturedCounts.GetValueOrDefault(source.RunId.Value)?.AccountCount ?? 0
                        : 0,
                source.AssignmentCount > 0
                    ? source.AssignmentCount
                    : source.ConnectorType is TechnicalConnectionTypes.SqlServer
                        or TechnicalConnectionTypes.GenericDatabase or TechnicalConnectionTypes.GenericOdbc
                        ? source.RecordsRead
                        : 0,
                source.TechnicalAccessCount > 0
                    ? source.TechnicalAccessCount
                    : source.RunId.HasValue
                        ? capturedCounts.GetValueOrDefault(source.RunId.Value)?.TechnicalAccessCount ?? 0
                        : 0,
                source.TargetAccountCount))
            .ToList();
    }
}
