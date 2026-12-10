using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyPersonRouteView(
    string RouteKey,
    Guid PersonPublicId,
    string PersonName,
    string EmployeeNumber,
    IReadOnlyList<string> Accounts,
    string State,
    IReadOnlyList<CertificationHierarchyNodeView> Path
);
