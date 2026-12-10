using SATAxis.Application.Connectors;

namespace SATAxis.Application.Certification;

public static class CertificationSourceCoverageProjector
{
    public static IReadOnlyList<CertificationEvaluation> Project(
        IReadOnlyList<CertificationSourceCoverageRecipient> recipients,
        IReadOnlyList<CertificationEvidenceSourceResult> sources,
        IReadOnlyList<CertificationEvaluation> accessEvaluations)
    {
        var sourcesByConnector = sources
            .Where(source => source.ConnectorId != Guid.Empty)
            .GroupBy(source => source.ConnectorId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var evaluations = new List<CertificationEvaluation>();
        foreach (var recipient in recipients.DistinctBy(value => (value.PersonId, value.AccountId,
                     value.BusinessApplicationId, value.ConnectorPublicId)))
        {
            sourcesByConnector.TryGetValue(recipient.ConnectorPublicId, out var connectorSources);
            connectorSources ??= [];
            if (connectorSources.Length > 0
                && connectorSources.All(CertificationEvidenceSourceEvaluator.IsNotApplicable))
            {
                continue;
            }
            if (connectorSources.Any(source =>
                    CertificationEvidenceSourceEvaluator.ProvesAbsence(source, recipient.AccountId))
                || accessEvaluations.Any(evaluation => evaluation.PersonId == recipient.PersonId
                    && evaluation.AccountId == recipient.AccountId
                    && evaluation.RecipientResolution?.ConnectorId == recipient.ConnectorPublicId
                    && evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent))
            {
                continue;
            }
            if (accessEvaluations.Any(evaluation =>
                    evaluation.PersonId == recipient.PersonId
                    && evaluation.AccountId == recipient.AccountId
                    && evaluation.RecipientResolution?.ConnectorId == recipient.ConnectorPublicId
                    && evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
                    && (evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountNotIdentified
                        || evaluation.BusinessApplicationId == recipient.BusinessApplicationId
                            && evaluation.EvaluationReasonCode == CertificationEvaluationReasonCodes.MissingSourceEvidence)
                    && evaluation.AccessKind != CertificationAccessKinds.EvidenceCoverage))
            {
                continue;
            }

            var source = connectorSources.FirstOrDefault();
            var connectorName = !string.IsNullOrWhiteSpace(source?.ConnectorName)
                ? source!.ConnectorName : recipient.ConnectorName;
            var connectorLabel = string.IsNullOrWhiteSpace(connectorName) ? "seleccionado" : connectorName;
            var reason = source is null
                ? $"No se registró una captura del Conector {connectorLabel} para la Cuenta {recipient.AccountName}."
                : CertificationEvidenceSourceEvaluator.IsAvailable(source)
                    ? $"La captura del Conector {connectorLabel} no acreditó la ausencia de accesos para la Cuenta {recipient.AccountName}."
                    : $"La captura del Conector {connectorLabel} no aportó evidencia utilizable para la Cuenta {recipient.AccountName}. "
                      + (string.IsNullOrWhiteSpace(source.Message) ? "Revise el resultado de la captura." : source.Message.Trim());
            evaluations.Add(new CertificationEvaluation(
                $"EvidenceCoverage|{recipient.PersonId}|{recipient.AccountId}|{recipient.BusinessApplicationId}|{recipient.ConnectorPublicId:N}",
                recipient.PersonId, recipient.AccountId, recipient.TechnicalPlatformId,
                recipient.BusinessApplicationId, CertificationAccessKinds.EvidenceCoverage, null,
                $"EVIDENCE_{recipient.ConnectorPublicId:N}", "Cobertura de evidencia del Conector",
                CertificationAccessComparisonResults.NotEvaluable, false, false, "Medium",
                "Revisar evidencia del Conector", reason, [], [], false,
                AccountName: recipient.AccountName, TechnicalPlatformName: recipient.TechnicalPlatformName,
                ApplicationName: recipient.ApplicationName,
                EvaluationReasonCode: CertificationEvaluationReasonCodes.MissingSourceEvidence,
                ConnectorName: connectorName));
        }
        return evaluations;
    }
}
