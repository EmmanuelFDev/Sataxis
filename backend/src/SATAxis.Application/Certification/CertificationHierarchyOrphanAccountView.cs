using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyOrphanAccountView(
    string Key,
    string TechnicalPlatformName,
    string ApplicationName,
    string AccountName,
    string State,
    int Accesses,
    int Findings,
    int NotEvaluableAccesses
);
