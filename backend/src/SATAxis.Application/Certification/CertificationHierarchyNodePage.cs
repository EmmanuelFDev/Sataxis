using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyNodePage(
    Guid RunId,
    string ParentKey,
    int Page,
    int PageSize,
    int TotalCount,
    bool ParentFound,
    IReadOnlyList<CertificationHierarchyNodeView> Items
);
