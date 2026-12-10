namespace SATAxis.Application.Certification;

public sealed record CertificationOrphanAccountContribution(string GroupIdentity, string Key,
    string TechnicalPlatformName, string ApplicationName, string AccountName, string OutcomeIdentity, string Outcome);

public static partial class CertificationHierarchyProjection
{
    // Una contribución por evaluación. La identidad y clasificación históricas
    // conservan el mismo productor para consolidación SQL y proyección local.
    public static IEnumerable<CertificationOrphanAccountContribution> OrphanAccountContributions(
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> technicalScopeApplications)
    {
        foreach (var evaluation in InTechnicalScope(evaluations, technicalScopeApplications)
                     .Where(evaluation => !evaluation.PersonId.HasValue))
        {
            var frozenApplication = FindScopeApplication(evaluation, technicalScopeApplications);
            var platform = ValueOrFallback(frozenApplication?.TechnicalPlatformName ?? evaluation.TechnicalPlatformName,
                "Plataforma no identificada");
            var application = ValueOrFallback(frozenApplication?.ApplicationName ?? evaluation.ApplicationName,
                "Aplicación no identificada");
            var account = ValueOrFallback(evaluation.AccountName, "Cuenta no identificada");
            var identity = string.Join('|', EntityIdentity("technical-platform", evaluation.TechnicalPlatformId, platform),
                EntityIdentity("application", evaluation.BusinessApplicationId, application),
                EntityIdentity("account", evaluation.AccountId, account));
            yield return new(identity, StableKey(identity), platform, application, account,
                EvaluationKey(evaluation, identity), EvaluationOutcome(evaluation));
        }
    }
}
