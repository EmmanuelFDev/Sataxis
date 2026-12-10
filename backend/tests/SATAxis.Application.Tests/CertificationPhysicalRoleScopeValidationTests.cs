using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class CertificationPhysicalRoleScopeValidationTests
{
    [Theory]
    [InlineData(TechnicalRoleMaterializationModes.PlatformEntitlement, false, true)]
    [InlineData(TechnicalRoleMaterializationModes.LogicalContainer, false, false)]
    [InlineData(TechnicalRoleMaterializationModes.LogicalContainer, true, true)]
    [InlineData(null, false, false)]
    public void ResolvedScopeAcceptsPhysicalRolesWithoutRequiringPermissions(
        string? materializationMode, bool includePermission, bool expectedValid)
    {
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(true));
        var roles = materializationMode is null ? Array.Empty<TechnicalRole>() :
            [new TechnicalRole { Id = 10, Code = "ROL-QA", MaterializationMode = materializationMode }];
        var entities = new CertificationWorkbenchScopeEntities(
            [new Person { Id = 1, FirstName = "Persona", LastName = "QA" }],
            [new Account { Id = 2, PersonId = 1 }],
            [], [], roles,
            includePermission ? [new TechnicalPermission { Id = 20 }] : []);
        var resolved = new CertificationResolvedDefinitionScope(
            definition, [1], [2], [4], [], roles.Select(role => role.Id).ToArray(),
            includePermission ? [20] : [], [], "Alcance QA");

        var scope = CertificationWorkbenchResolvedScopeProjector.ProjectDefinition(resolved, entities);
        var error = CertificationWorkbenchResolvedScopeValidator.Validate(scope);

        Assert.Equal(expectedValid, error is null);
        Assert.Equal(materializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement,
            scope.HasPhysicalRoles);
        Assert.Equal(!expectedValid, scope.Warnings.Any(warning =>
            warning.Contains("Roles físicos ni Permisos técnicos", StringComparison.Ordinal)));
        if (!includePermission) Assert.Empty(scope.Permissions);
        Assert.Equal(roles.Length, scope.Roles.Count);
    }
}
