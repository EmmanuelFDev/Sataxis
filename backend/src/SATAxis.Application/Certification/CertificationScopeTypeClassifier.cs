namespace SATAxis.Application.Certification;

public static class CertificationScopeTypeClassifier
{
    private static readonly string[] PersonScopeTypes =
    {
        CertificationOrganizationalDimensionTypes.Person,
        "ByPerson",
        "PersonApplication",
        "PersonTechnicalPlatform"
    };

    private static readonly string[] TechnicalScopeTypes =
    {
        CertificationTechnicalDimensionTypes.Application,
        CertificationTechnicalDimensionTypes.Connector,
        CertificationTechnicalDimensionTypes.TechnicalPlatform,
        CertificationTechnicalDimensionTypes.TechnicalRole,
        CertificationTechnicalDimensionTypes.TechnicalPermission,
        "Account",
        "CriticalPermissions"
    };

    public static bool IsTechnical(
        string? scopeType
    )
    {
        return scopeType is not null
               && TechnicalScopeTypes.Contains(
                   scopeType,
                   StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsPerson(
        string scopeType
    )
    {
        return PersonScopeTypes.Contains(
            scopeType,
            StringComparer.OrdinalIgnoreCase);
    }
}
