using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationEvidenceSourceEvaluator
{
    public const string NoTargets = "Sin objetivos";

    public static bool IsNotApplicable(CertificationEvidenceSourceResult source)
    {
        return source.Status == NoTargets
               && source.TargetAccountCount == 0
               && !source.RunId.HasValue;
    }

    public static bool RequiresRetry(CertificationEvidenceSourceResult source)
    {
        return !IsAvailable(source) && !IsNotApplicable(source);
    }

    public static bool IsAvailable(
        CertificationEvidenceSourceResult source
    )
        => IsAvailable(source.Status, source.RunId, source.ErrorCount, source.RecordsRead, source.WarningCount,
            source.AbsenceEvidenceComplete, source.AbsenceAccountIds is { Count: > 0 }, source.ConfirmedAbsentAccounts is { Count: > 0 });

    // La proyección de reportes puede validar los detalles por flujo y conservar
    // sólo estos hechos. No necesita retener todos los IDs y sus pruebas.
    public static bool IsAvailable(string status, Guid? runId, int errorCount, int recordsRead, int warningCount,
        bool? absenceEvidenceComplete, bool hasAbsenceAccountIds, bool hasConfirmedAbsentAccounts)
    {
        return runId.HasValue
               && errorCount == 0
               && (status is ConnectorRunStatuses.Completed
                   or ConnectorRunStatuses.CompletedWithWarnings
                   or "Success")
               && (recordsRead > 0 || (absenceEvidenceComplete ?? warningCount == 0)
                   || hasAbsenceAccountIds || hasConfirmedAbsentAccounts);
    }

    public static bool ProvesAbsence(CertificationEvidenceSourceResult source)
    {
        return IsAvailable(source)
               && (source.AbsenceEvidenceComplete
                   ?? (source.WarningCount == 0
                       && source.Status is ConnectorRunStatuses.Completed or "Success"));
    }

    public static bool ProvesAbsence(CertificationEvidenceSourceResult source, long accountId)
    {
        return IsAvailable(source)
               && source.AbsenceAccountIds?.Contains(accountId) == true;
    }

    public static bool ConfirmsExternalAccountAbsence(CertificationEvidenceSourceResult source, CertificationAccessFact fact)
    {
        var recipient = fact.RecipientResolution;
        return IsAvailable(source) && fact.AccountId.HasValue && fact.PersonId.HasValue
            && recipient?.Status == CertificationRecipientResolutionStatuses.Resolved
            && source.ConnectorId == recipient.ConnectorId
            && source.ConfirmedAbsentAccounts?.Any(absence => absence.AccountId == fact.AccountId
                && absence.PersonId == fact.PersonId
                && absence.ExternalAccountId == recipient.ExternalAccountId
                && absence.ExternalAccountIdType == recipient.ExternalAccountIdType
                && absence.ExternalScope == recipient.ExternalScope
                && (AccountTableAbsenceEvidence.Read(absence.EvidenceJson) is { } tableEvidence
                    ? tableEvidence.Matches(absence, fact, recipient)
                    : !string.IsNullOrWhiteSpace(recipient.ExternalAccountId)
                        && !string.IsNullOrWhiteSpace(absence.EvidenceJson))) == true;
    }

    public static bool CaptureProvesAbsence(
        string status,
        int errorCount,
        int warningCount,
        IReadOnlyList<string> warningCodes)
    {
        if (errorCount != 0 || warningCount != warningCodes.Count)
        {
            return false;
        }
        if (warningCount == 0)
        {
            return status is ConnectorRunStatuses.Completed or "Success";
        }
        return status == ConnectorRunStatuses.CompletedWithWarnings
               && warningCodes.All(code => code == ConnectorCaptureWarningCodes.UnmappedAccess);
    }

    public static bool CaptureMayProveAccountAbsence(
        string status,
        int errorCount,
        int warningCount,
        IReadOnlyList<string> warningCodes)
    {
        if (errorCount != 0 || warningCount != warningCodes.Count)
        {
            return false;
        }
        if (warningCount == 0)
        {
            return status is ConnectorRunStatuses.Completed or "Success";
        }
        return status == ConnectorRunStatuses.CompletedWithWarnings
               && warningCodes.All(code => code is ConnectorCaptureWarningCodes.UnmappedAccess
                   or ConnectorCaptureWarningCodes.AmbiguousAccess
                   or ConnectorCaptureWarningCodes.UnresolvedAccount
                   or ConnectorCaptureWarningCodes.IdentityResolutionError
                   or ConnectorCaptureWarningCodes.IncompleteCoverage
                   // Sólo habilitan consultar completeAccountIds; no acreditan cobertura global.
                   or ConnectorCaptureWarningCodes.SapRoleCompositionInconsistent
                   or ConnectorCaptureWarningCodes.SapUnrelatedMasterDataWarning);
    }
}
