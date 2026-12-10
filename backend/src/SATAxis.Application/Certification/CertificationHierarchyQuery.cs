using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyQuery(
    string ParentKey = "",
    int Page = 1,
    int PageSize = 50,
    string ApplicationKey = ""
);
