namespace SATAxis.Application.Certification;

public static class CertificationRunCoverageProjector
{
    public static CertificationRunCoverage Project(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationPersonResult> people,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> applications)
    {
        var population = people.DistinctBy(person => person.Person.PersonId).ToArray();
        var platforms = applications.Select(application => (
                Id: PlatformKey(application.TechnicalPlatformId),
                Label: application.TechnicalPlatformName))
            .Concat(evaluations.Select(item => (Id: PlatformKey(item.TechnicalPlatformId), Label: item.TechnicalPlatformName)))
            .DistinctBy(platform => platform.Id)
            .Select(platform =>
            {
                var items = evaluations.Where(item => PlatformKey(item.TechnicalPlatformId) == platform.Id).ToArray();
                var byPerson = items.Where(item => item.PersonId.HasValue).ToLookup(item => item.PersonId!.Value);
                var metrics = population.Select(person => CertificationPersonResultSemantics.Consolidate(
                    byPerson[person.Person.PersonId].Select(Outcome))).ToArray();
                return Row(platform.Id, string.IsNullOrWhiteSpace(platform.Label) ? "Plataforma no identificada" : platform.Label,
                    items, metrics);
            }).OrderBy(row => row.Label, StringComparer.OrdinalIgnoreCase).ToArray();

        var units = population.Select(person => (Person: person, Unit: PrimaryUnit(person.Person))).ToArray();
        var unitByPerson = units.ToDictionary(entry => entry.Person.Person.PersonId, entry => entry.Unit.Id);
        var organizationUnits = units.Select(entry => entry.Unit)
            .Concat(evaluations.Any(item => !item.PersonId.HasValue || !unitByPerson.ContainsKey(item.PersonId.Value))
                ? new[] { (Id: "organization:unassigned", Label: "Unidad organizativa no informada") }
                : Array.Empty<(string Id, string Label)>())
            .DistinctBy(unit => unit.Id)
            .Select(unit => Row(unit.Id, unit.Label,
                evaluations.Where(item => (item.PersonId.HasValue && unitByPerson.TryGetValue(item.PersonId.Value, out var unitId)
                    ? unitId : "organization:unassigned") == unit.Id).ToArray(),
                units.Where(entry => entry.Unit.Id == unit.Id).Select(entry => entry.Person.Metrics).ToArray()))
            .OrderBy(row => row.Label, StringComparer.OrdinalIgnoreCase).ToArray();

        return new(platforms, organizationUnits);
    }

    private static CertificationRunCoverageRow Row(string id, string label,
        IReadOnlyList<CertificationEvaluation> items, IReadOnlyList<CertificationPersonResultMetrics> people)
    {
        var metrics = CertificationPersonResultSemantics.Consolidate(items.Select(Outcome));
        return new(id, label, people.Count,
            people.Count(person => person.Status is CertificationPersonResultStatuses.CertifiedWithoutFindings
                or CertificationPersonResultStatuses.WithFindings or CertificationPersonResultStatuses.NoApplicableAccess),
            people.Count(person => person.Status == CertificationPersonResultStatuses.CoverageIncomplete),
            metrics.TotalItems - metrics.NotApplicableCount, metrics.EvaluatedCount, metrics.CompliantCount,
            metrics.NotEvaluableCount, metrics.FindingCount,
            items.Count(item => item.AccessKind == CertificationAccessKinds.PlatformAccount
                && CertificationPersonResultSemantics.IsFinding(item.AccessComparisonResult)),
            !metrics.EvidenceComplete || people.Any(person => person.Status == CertificationPersonResultStatuses.CoverageIncomplete));
    }

    private static CertificationPersonAccessOutcome Outcome(CertificationEvaluation item)
        => new(item.AccessComparisonResult, item.EvaluationReasonCode, item.AccessKind);

    private static string PlatformKey(long? id) => id.HasValue ? $"platform:{id.Value}" : "platform:unidentified";

    private static (string Id, string Label) PrimaryUnit(CertificationPersonContextSnapshot person)
    {
        var assignment = person.FormalAssignments.FirstOrDefault(assignment => assignment.IsPrimary)
            ?? person.FormalAssignments.FirstOrDefault();
        var unit = assignment?.OrganizationPath.LastOrDefault();
        return unit is null ? ("organization:unassigned", "Unidad organizativa no informada")
            : ($"organization:{unit.Id}", unit.Name);
    }
}
