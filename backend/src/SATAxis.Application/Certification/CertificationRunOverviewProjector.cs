using SATAxis.Application.Connectors;

namespace SATAxis.Application.Certification;

public static class CertificationRunOverviewProjector
{
    public static CertificationRunOverview Project(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> people,
        IReadOnlyList<CertificationEvidenceSourceResult> sources)
    {
        var accesses = evaluations.Where(item => CertificationPersonIncidentProjector.IsAccess(item.AccessKind)).ToArray();
        var accessMetrics = CertificationPersonResultSemantics.Consolidate(accesses.Select(item =>
            new CertificationPersonAccessOutcome(item.AccessComparisonResult, item.EvaluationReasonCode, item.AccessKind)));
        var incidents = evaluations.GroupBy(item => item.PersonId)
            .SelectMany(person => CertificationPersonIncidentProjector.Project(person.ToArray())
                .Select(incident => (PersonId: person.Key, Incident: incident)))
            .ToArray();
        var incidentGroups = incidents
            .GroupBy(row => (row.Incident.ReasonCode, row.Incident.ConnectorId,
                ConnectorIdentity: row.Incident.ConnectorId.HasValue ? string.Empty : row.Incident.ConnectorName))
            .Select(group =>
            {
                var first = group.First().Incident;
                var unique = group.DistinctBy(row => row.Incident.Id).ToArray();
                return new CertificationRunIncidentGroup(
                    $"{first.ConnectorId?.ToString("N") ?? first.ConnectorName}:{first.ReasonCode}",
                    first.ReasonCode, first.Title, first.ConnectorId, first.ConnectorName,
                    unique.Any(row => row.Incident.Severity == "Error") ? "Error" : "Desvío",
                    unique.Length, unique.Where(row => row.PersonId.HasValue).Select(row => row.PersonId).Distinct().Count(),
                    unique.Sum(row => row.Incident.AffectedAccessCount), CertificationRunIncidentProjector.NextStep(first.ReasonCode));
            })
            .OrderBy(group => group.ConnectorName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Id, StringComparer.Ordinal)
            .ToArray();

        int CountAccesses(string result) => accesses.Count(item => item.AccessComparisonResult == result);
        return new CertificationRunOverview(
            people.Count,
            people.Count(person => person.Metrics.Status is CertificationPersonResultStatuses.CertifiedWithoutFindings
                or CertificationPersonResultStatuses.NoApplicableAccess),
            evaluations.Where(item => item.PersonId.HasValue && CertificationPersonResultSemantics.IsFinding(item.AccessComparisonResult))
                .Select(item => item.PersonId).Distinct().Count(),
            people.Count(person => person.Metrics.Status == CertificationPersonResultStatuses.CoverageIncomplete),
            people.Count(person => person.Metrics.Status == CertificationPersonResultStatuses.NoApplicableAccess),
            people.Count(person => person.Metrics.Status is CertificationPersonResultStatuses.CertifiedWithoutFindings
                or CertificationPersonResultStatuses.WithFindings
                or CertificationPersonResultStatuses.NoApplicableAccess),
            accessMetrics.TotalItems, accessMetrics.EvaluatedCount, accessMetrics.CompliantCount,
            accessMetrics.FindingCount, accessMetrics.NotEvaluableCount, accessMetrics.NotApplicableCount,
            CountAccesses(CertificationAccessComparisonResults.Missing), CountAccesses(CertificationAccessComparisonResults.Excess),
            CountAccesses(CertificationAccessComparisonResults.Forbidden), CountAccesses(CertificationAccessComparisonResults.Orphan),
            CountAccesses(CertificationAccessComparisonResults.Unmapped),
            evaluations.Count(item => !CertificationPersonIncidentProjector.IsAccess(item.AccessKind)
                && CertificationPersonResultSemantics.IsFinding(item.AccessComparisonResult)),
            sources.Count(CertificationEvidenceSourceEvaluator.ProvesAbsence),
            sources.Count(source => CertificationEvidenceSourceEvaluator.IsAvailable(source)
                && !CertificationEvidenceSourceEvaluator.ProvesAbsence(source)),
            sources.Count(CertificationEvidenceSourceEvaluator.RequiresRetry),
            sources.Count(CertificationEvidenceSourceEvaluator.IsNotApplicable), incidentGroups);
    }

}
