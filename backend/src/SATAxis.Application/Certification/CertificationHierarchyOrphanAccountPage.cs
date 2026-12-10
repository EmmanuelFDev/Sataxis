using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyOrphanAccountPage(
    Guid RunId,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<CertificationHierarchyOrphanAccountView> Items
);
