namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchLegacyScopeSelection(
    string ScopeType,
    Guid? TechnicalPlatformPublicId,
    Guid? BusinessApplicationPublicId,
    Guid? OrganizationUnitPublicId,
    bool IncludeOrganizationDescendants,
    Guid? PositionPublicId,
    Guid? LaborRolePublicId,
    IReadOnlyList<Guid> PersonPublicIds,
    Guid? AccountPublicId,
    Guid? TechnicalRolePublicId,
    Guid? TechnicalPermissionPublicId,
    string TribeCode,
    string SquadCode,
    string ChapterCode,
    string GuildCode,
    IReadOnlyList<Guid> ConnectorPublicIds,
    bool IsPersonScope,
    bool IsIdentityDerivedScope
);
