using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyPersonSearchPage(
    Guid RunId,
    string Query,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<CertificationHierarchyPersonRouteView> Items
);
