using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyNodeView(
    string Key,
    string Type,
    string Code,
    string Name,
    bool IsAdditionalLaborRoleGroup,
    CertificationHierarchyStatistics Statistics,
    bool HasChildren,
    CertificationHierarchyPersonView? Person = null
);
