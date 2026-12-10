using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class LifecycleSchemaFieldsContractTests
{
    [Fact]
    public void FormalRoleRelationsDoNotPersistUnusedRequiredFlag()
    {
        using var db = new SataxisDbContext(
            new DbContextOptionsBuilder<SataxisDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        Assert.Null(db.Model.FindEntityType(typeof(PositionLaborRole))!.FindProperty("IsRequired"));
        Assert.Null(db.Model.FindEntityType(typeof(OrganizationUnitPositionLaborRole))!.FindProperty("IsRequired"));
    }

    [Fact]
    public void PersistentEntitiesExposeLogicalDeletionExceptPhysicalCompositions()
    {
        using var db = new SataxisDbContext(
            new DbContextOptionsBuilder<SataxisDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        var entityTypes = db.Model.GetEntityTypes()
            .Where(entityType => string.Equals(
                entityType.ClrType.Namespace,
                "SATAxis.Domain.Entities",
                StringComparison.Ordinal))
            .OrderBy(entityType => entityType.ClrType.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(128, entityTypes.Length);

        var withoutLogicalDeletion = entityTypes
            .Where(entityType => entityType.FindProperty(nameof(BaseEntity.IsDeleted)) is null)
            .Select(entityType => entityType.ClrType)
            .ToArray();

        Assert.Equal(
            new[]
            {
                typeof(ActionGovernancePolicyOperation),
                typeof(AgileStructureRoleTechnicalPermission),
                typeof(AgileStructureRoleTechnicalRole),
                typeof(ModelChangeAttempt),
                typeof(ModelChangeSnapshot),
                typeof(NotificationFollowUp),
                typeof(SysDirectoryAuthorizationSession),
                typeof(SysRoleResourcePermission),
                typeof(TechnicalRoleComposition),
                typeof(TechnicalRolePermission)
            },
            withoutLogicalDeletion);

        var outsideBaseEntity = entityTypes
            .Where(entityType => !typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            .Select(entityType => entityType.ClrType)
            .ToArray();

        Assert.Equal(
            new[]
            {
                typeof(AccessChangeEntitySnapshot),
                typeof(ActionGovernancePolicyOperation),
                typeof(AgileStructureRoleTechnicalPermission),
                typeof(AgileStructureRoleTechnicalRole),
                typeof(ModelChangeAttempt),
                typeof(ModelChangeSnapshot),
                typeof(NotificationFollowUp),
                typeof(SysDirectoryAuthorizationSession),
                typeof(SysRoleResourcePermission),
                typeof(TechnicalRoleComposition),
                typeof(TechnicalRolePermission)
            },
            outsideBaseEntity);
    }
}
