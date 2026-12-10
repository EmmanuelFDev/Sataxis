namespace SATAxis.Application.Certification;

public static class CertificationPersonResultProjector
{
    public static List<CertificationPersonResult> Project(
        IReadOnlyList<CertificationPersonContextSnapshot> contexts,
        IReadOnlyDictionary<long, CertificationPersonAccessOutcome[]> resultsByPerson,
        long? campaignCompanyId,
        bool historicalContextAvailable
    )
    {
        return contexts
            .Where(context =>
                !campaignCompanyId.HasValue
                || context.CompanyId == campaignCompanyId)
            .Select(context =>
            {
                var metrics = CertificationPersonResultSemantics.Consolidate(
                    resultsByPerson.GetValueOrDefault(context.PersonId)
                    ?? Array.Empty<CertificationPersonAccessOutcome>());

                return new CertificationPersonResult(
                    context,
                    metrics,
                    historicalContextAvailable);
            })
            .ToList();
    }
}
