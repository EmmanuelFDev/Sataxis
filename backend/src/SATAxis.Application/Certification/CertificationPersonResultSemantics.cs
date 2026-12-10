namespace SATAxis.Application.Certification;

public static class CertificationPersonResultSemantics
{
    private static readonly HashSet<string> RecognizedResults = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificationAccessComparisonResults.Compliant,
        CertificationAccessComparisonResults.Missing,
        CertificationAccessComparisonResults.Excess,
        CertificationAccessComparisonResults.Forbidden,
        CertificationAccessComparisonResults.Orphan,
        CertificationAccessComparisonResults.Unmapped,
        CertificationAccessComparisonResults.NotApplicable,
        CertificationAccessComparisonResults.NotEvaluable
    };

    private static readonly HashSet<string> FindingResults = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificationAccessComparisonResults.Missing,
        CertificationAccessComparisonResults.Excess,
        CertificationAccessComparisonResults.Forbidden,
        CertificationAccessComparisonResults.Orphan,
        CertificationAccessComparisonResults.Unmapped
    };

    public static CertificationPersonResultMetrics Consolidate(
        IEnumerable<string?> comparisonResults)
    {
        return Consolidate(comparisonResults.Select(result =>
            new CertificationPersonAccessOutcome(result)));
    }

    public static CertificationPersonResultMetrics Consolidate(
        IEnumerable<CertificationPersonAccessOutcome> accessOutcomes)
    {
        var accumulator = new Accumulator();
        foreach (var outcome in accessOutcomes) accumulator.Add(outcome);
        return accumulator.Build();
    }

    // Permite consolidar grupos SQL sin crear una entrada por cada Ítem.
    // Las reglas de clasificación permanecen en este único lugar.
    public sealed class Accumulator
    {
        private int _outcomes, _totalAccess, _notApplicable, _inconclusive, _compliant, _findings, _accountFindings;
        private bool _evidenceIncomplete, _recipientIncomplete, _sourceIncomplete;

        public void Add(CertificationPersonAccessOutcome outcome, int count = 1)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "La cantidad de resultados no puede ser negativa.");
            if (count == 0) return;
            var result = outcome.ComparisonResult?.Trim() ?? string.Empty;
            var access = CertificationPersonIncidentProjector.IsAccess(outcome.AccessKind);
            var finding = IsFinding(result);
            var inconclusive = result.Equals(CertificationAccessComparisonResults.NotEvaluable, StringComparison.OrdinalIgnoreCase)
                || !RecognizedResults.Contains(result);
            checked
            {
                _outcomes += count;
                if (access)
                {
                    _totalAccess += count;
                    if (result.Equals(CertificationAccessComparisonResults.NotApplicable, StringComparison.OrdinalIgnoreCase)) _notApplicable += count;
                    if (inconclusive) _inconclusive += count;
                    if (result.Equals(CertificationAccessComparisonResults.Compliant, StringComparison.OrdinalIgnoreCase)) _compliant += count;
                    if (finding) _findings += count;
                }
                else if (finding) _accountFindings += count;
            }
            _evidenceIncomplete |= outcome.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent || inconclusive;
            _recipientIncomplete |= outcome.EvaluationReasonCode.Equals(CertificationEvaluationReasonCodes.MissingRecipientAccount, StringComparison.OrdinalIgnoreCase)
                || outcome.EvaluationReasonCode.Equals(CertificationEvaluationReasonCodes.AmbiguousRecipientAccount, StringComparison.OrdinalIgnoreCase)
                || outcome.EvaluationReasonCode.Equals(CertificationEvaluationReasonCodes.MissingApplicationConnector, StringComparison.OrdinalIgnoreCase)
                || outcome.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent;
            _sourceIncomplete |= inconclusive && !IsRecipientResolutionReason(outcome.EvaluationReasonCode);
        }

        public CertificationPersonResultMetrics Build()
        {
            var evaluated = checked(_compliant + _findings);
            var evidenceComplete = !_evidenceIncomplete;
            var withoutApplicableAccess = evaluated == 0 && _inconclusive == 0 && evidenceComplete && _accountFindings == 0;
            var evaluationCoverage = !evidenceComplete
                ? evaluated > 0
                    ? CertificationPersonEvaluationCoverageStatuses.PartiallyEvaluated
                    : CertificationPersonEvaluationCoverageStatuses.NotEvaluable
                : withoutApplicableAccess
                    ? CertificationPersonEvaluationCoverageStatuses.NoApplicableAccess
                    : CertificationPersonEvaluationCoverageStatuses.Complete;
            var status = !evidenceComplete
                ? CertificationPersonResultStatuses.CoverageIncomplete
                : _findings > 0 || _accountFindings > 0
                    ? CertificationPersonResultStatuses.WithFindings
                    : withoutApplicableAccess
                        ? CertificationPersonResultStatuses.NoApplicableAccess
                        : CertificationPersonResultStatuses.CertifiedWithoutFindings;

            return new CertificationPersonResultMetrics(
                status, _totalAccess, evaluated, _compliant, _findings, _inconclusive,
                evidenceComplete, withoutApplicableAccess, _notApplicable, evaluationCoverage,
                !_sourceIncomplete, !_recipientIncomplete)
            {
                AccountFindingCount = _accountFindings
            };
        }
    }

    public static bool IsFinding(string? comparisonResult)
        => FindingResults.Contains(comparisonResult?.Trim() ?? string.Empty);

    private static bool IsRecipientResolutionReason(
        string? reasonCode
    )
    {
        return reasonCode?.Trim() switch
        {
            CertificationEvaluationReasonCodes.MissingRecipientAccount => true,
            CertificationEvaluationReasonCodes.AmbiguousRecipientAccount => true,
            CertificationEvaluationReasonCodes.MissingApplicationConnector => true,
            _ => false
        };
    }
}
