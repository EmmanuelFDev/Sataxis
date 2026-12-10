using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyStatistics(
    int People,
    int Ok,
    int Deviation,
    int CoverageIncomplete,
    decimal OkPercentage,
    decimal DeviationPercentage,
    decimal CoverageIncompletePercentage,
    int Accesses,
    int EvaluatedAccesses,
    int CompliantAccesses,
    int Findings,
    int NotEvaluableAccesses,
    int NoApplicableAccess = 0,
    decimal NoApplicableAccessPercentage = 0
);
