using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

/// <summary>Clasifica sólo la identidad congelada de una Cuenta receptora; no acredita ausencia física.</summary>
public static class CertificationExternalAccountIdentification
{
    public static CertificationAccessFact Classify(CertificationAccessFact fact, CertificationEvidenceSourceResult? source)
    {
        if (fact.AccessKind is not (CertificationAccessKinds.TechnicalRole or CertificationAccessKinds.TechnicalPermission)
            || !fact.AccountId.HasValue || !fact.ExpectedSources.Any(source =>
                !source.ExpectedState.Equals(CertificationExpectedStates.Forbidden, StringComparison.OrdinalIgnoreCase))
            || fact.ObservedSources.Count != 0
            || fact.EvidenceAvailable || fact.ExternalAccountAbsenceConfirmed
            || !string.IsNullOrEmpty(fact.EvaluationReasonCode)
                && fact.EvaluationReasonCode != CertificationEvaluationReasonCodes.MissingSourceEvidence
            || !IsNotIdentified(fact.RecipientResolution, source)) return fact;
        return fact with
        {
            EvaluationReasonCode = CertificationEvaluationReasonCodes.ExternalAccountNotIdentified,
            EvidenceFailureExplanation = Explanation(fact.RecipientResolution!)
        };
    }

    public static CertificationEvaluation Project(CertificationEvaluation evaluation, IReadOnlyList<CertificationEvidenceSourceResult> sources)
        => ProjectWithSourceAvailability(evaluation, connectorId => sources.FirstOrDefault(source => source.ConnectorId == connectorId) is { } source
            && CertificationEvidenceSourceEvaluator.IsAvailable(source));

    public static CertificationEvaluation ProjectWithSourceAvailability(CertificationEvaluation evaluation, Func<Guid, bool> sourceIsAvailable)
    {
        if (!CertificationPersonIncidentProjector.IsAccess(evaluation.AccessKind)
            || evaluation.AccessComparisonResult != CertificationAccessComparisonResults.NotEvaluable
            || evaluation.EvaluationReasonCode != CertificationEvaluationReasonCodes.MissingSourceEvidence
            || !evaluation.Expected || evaluation.Observed || !evaluation.AccountId.HasValue
            || evaluation.EvidenceAvailable
            || !IsNotIdentified(evaluation.RecipientResolution, sourceIsAvailable))
            return evaluation;
        return evaluation with
        {
            EvaluationReasonCode = CertificationEvaluationReasonCodes.ExternalAccountNotIdentified,
            Recommendation = "ResolveExternalIdentity",
            // Se conserva también la explicación original, cuyos orígenes siguen congelados.
            EvaluationExplanation = Explanation(evaluation.RecipientResolution!) + " " + evaluation.EvaluationExplanation
        };
    }

    public static string Explanation(CertificationRecipientResolutionSnapshot recipient)
        => $"La Cuenta receptora {recipient.AccountName} está definida para la Aplicación {recipient.BusinessApplicationName}, "
            + $"pero el Conector {recipient.ConnectorName} no pudo identificarla dentro de su ámbito de consulta "
            + "(resultado: no encontrada). Verifique la Cuenta y el ámbito del Conector y obtenga nueva evidencia de sus accesos.";

    private static bool IsNotIdentified(CertificationRecipientResolutionSnapshot? recipient, CertificationEvidenceSourceResult? source)
        => IsNotIdentified(recipient, connectorId => source is not null && source.ConnectorId == connectorId
            && CertificationEvidenceSourceEvaluator.IsAvailable(source));

    private static bool IsNotIdentified(CertificationRecipientResolutionSnapshot? recipient, Func<Guid, bool> sourceIsAvailable)
        => recipient is { Status: CertificationRecipientResolutionStatuses.Resolved, CandidateCount: 1, AccountId: not null,
                AccountTechnicalConnectionResolutionStatus: AccountTechnicalConnectionResolutionStatuses.NotFound }
            && !string.IsNullOrWhiteSpace(recipient.AccountName)
            && string.IsNullOrWhiteSpace(recipient.ExternalAccountId)
            && sourceIsAvailable(recipient.ConnectorId);
}
