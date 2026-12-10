using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyTechnicalApplication(
    long? TechnicalPlatformId,
    string TechnicalPlatformCode,
    string TechnicalPlatformName,
    long BusinessApplicationId,
    string ApplicationCode,
    string ApplicationName,
    IReadOnlyList<Guid>? ConnectorIds
);
