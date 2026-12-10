using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyPersonView(
    Guid Id,
    string EmployeeNumber,
    IReadOnlyList<string> Accounts,
    string State
);
