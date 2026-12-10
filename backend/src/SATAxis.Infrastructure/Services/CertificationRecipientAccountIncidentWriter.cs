using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationRecipientAccountIncidentWriter
{
    private static readonly string[] RecipientDeviationTypes =
    [
        AccessDeviationTypes.MissingRecipientAccount,
        AccessDeviationTypes.AmbiguousRecipientAccount
    ];

    private static readonly string[] ActiveDeviationStatuses =
    [
        AccessDeviationStatuses.Open,
        AccessDeviationStatuses.InReview,
        AccessDeviationStatuses.PendingRemediation
    ];

    internal static async Task<IReadOnlyList<CertificationEvaluation>> RegisterAsync(
        SataxisDbContext db,
        long campaignId,
        long certifierSysUserId,
        IReadOnlyList<CertificationEvaluation> evaluations,
        DateTimeOffset detectedAt,
        CancellationToken cancellationToken
    )
    {
        var unresolvedTargets = evaluations
            .Where(IsRecipientIncident)
            .GroupBy(evaluation => new
            {
                PersonId = evaluation.PersonId!.Value,
                BusinessApplicationConnectorId = evaluation.RecipientResolution!.BusinessApplicationConnectorInternalId!.Value
            })
            .Select(group => group
                .OrderByDescending(evaluation => evaluation.RecipientResolution!.CandidateCount)
                .First())
            .ToArray();

        if (unresolvedTargets.Length == 0)
        {
            return evaluations;
        }

        var personIds = unresolvedTargets.Select(evaluation => evaluation.PersonId!.Value).Distinct().ToArray();
        var applicationConnectorIds = unresolvedTargets
            .Select(evaluation => evaluation.RecipientResolution!.BusinessApplicationConnectorInternalId!.Value)
            .Distinct()
            .ToArray();
        var existing = await db.AccessDeviations
            .IgnoreQueryFilters()
            .Where(deviation => deviation.PersonId.HasValue
                                && personIds.Contains(deviation.PersonId.Value)
                                && deviation.BusinessApplicationConnectorId.HasValue
                                && applicationConnectorIds.Contains(deviation.BusinessApplicationConnectorId.Value)
                                && RecipientDeviationTypes.Contains(deviation.DeviationType))
            .ToListAsync(cancellationToken);
        var relatedDeviationIds = new Dictionary<(long PersonId, long ApplicationConnectorId), Guid>();

        foreach (var evaluation in unresolvedTargets)
        {
            var resolution = evaluation.RecipientResolution!;
            var personId = evaluation.PersonId!.Value;
            var applicationConnectorId = resolution.BusinessApplicationConnectorInternalId!.Value;
            var isMissing = evaluation.EvaluationReasonCode.Equals(
                CertificationEvaluationReasonCodes.MissingRecipientAccount,
                StringComparison.OrdinalIgnoreCase);
            var deviationType = isMissing
                ? AccessDeviationTypes.MissingRecipientAccount
                : AccessDeviationTypes.AmbiguousRecipientAccount;
            var deviationNumber = $"CTA-REC-{personId}-{applicationConnectorId}-{(isMissing ? "SIN" : "MULTIPLE")}";
            var deviation = existing.FirstOrDefault(candidate => candidate.DeviationNumber == deviationNumber);

            if (deviation is null)
            {
                deviation = new AccessDeviation { DeviationNumber = deviationNumber };
                existing.Add(deviation);
                db.AccessDeviations.Add(deviation);
            }

            deviation.IsDeleted = false;
            deviation.DeletedAt = null;
            deviation.CertificationCampaignId ??= campaignId;
            deviation.DeviationType = deviationType;
            deviation.Status = AccessDeviationStatuses.Open;
            deviation.Severity = "Medium";
            deviation.PersonId = personId;
            deviation.AccountId = null;
            deviation.TechnicalPlatformId = evaluation.TechnicalPlatformId;
            deviation.BusinessApplicationId = evaluation.BusinessApplicationId;
            deviation.BusinessApplicationConnectorId = applicationConnectorId;
            deviation.TechnicalRoleId = null;
            deviation.TechnicalPermissionId = null;
            deviation.AssignedSysUserId = certifierSysUserId;
            deviation.Description = isMissing
                ? "La Identidad tiene acceso esperado para la vinculación Aplicación-Conector, pero no existe una Cuenta activa compatible."
                : $"La Identidad tiene acceso esperado para la vinculación Aplicación-Conector, pero existen {resolution.CandidateCount} Cuentas activas compatibles y SATAxis no seleccionará una automáticamente.";
            deviation.RecommendedAction = isMissing
                ? "Active o vincule una Cuenta compatible y selecciónela desde la Identidad o desde esta incidencia."
                : "Seleccione de forma explícita una Cuenta receptora desde la Identidad o desde esta incidencia.";
            deviation.ResolutionNotes = string.Empty;
            deviation.UpdatedAt = detectedAt;
            deviation.SourceDetectedAt = detectedAt;
            deviation.SourceEvidenceAt = detectedAt;

            foreach (var obsolete in existing.Where(candidate =>
                         candidate != deviation
                         && !candidate.IsDeleted
                         && candidate.PersonId == personId
                         && candidate.BusinessApplicationConnectorId == applicationConnectorId
                         && ActiveDeviationStatuses.Contains(candidate.Status)))
            {
                obsolete.Status = AccessDeviationStatuses.Closed;
                obsolete.ResolutionNotes = "La condición anterior cambió y fue reemplazada por una nueva incidencia de Cuenta receptora.";
                obsolete.UpdatedAt = detectedAt;
            }

            relatedDeviationIds[(personId, applicationConnectorId)] = deviation.PublicId;
        }

        return evaluations.Select(evaluation =>
        {
            var resolution = evaluation.RecipientResolution;
            if (resolution?.BusinessApplicationConnectorInternalId is not long applicationConnectorId
                || evaluation.PersonId is not long personId
                || !relatedDeviationIds.TryGetValue((personId, applicationConnectorId), out var deviationId))
            {
                return evaluation;
            }

            return evaluation with
            {
                RecipientResolution = resolution with { RelatedDeviationId = deviationId }
            };
        }).ToArray();
    }

    private static bool IsRecipientIncident(
        CertificationEvaluation evaluation
    )
    {
        return evaluation.Expected
               && evaluation.PersonId.HasValue
               && evaluation.BusinessApplicationId.HasValue
               && evaluation.RecipientResolution?.BusinessApplicationConnectorInternalId.HasValue == true
               && (evaluation.EvaluationReasonCode.Equals(
                       CertificationEvaluationReasonCodes.MissingRecipientAccount,
                       StringComparison.OrdinalIgnoreCase)
                   || evaluation.EvaluationReasonCode.Equals(
                       CertificationEvaluationReasonCodes.AmbiguousRecipientAccount,
                       StringComparison.OrdinalIgnoreCase));
    }
}
