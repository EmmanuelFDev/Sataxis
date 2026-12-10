using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalPermissionOperationModelTests
{
    private static async Task<List<ApprovalLevelDefinition>> LevelsAsync(SataxisDbContext db, int count)
    {
        var group = new SysGroup { Code = "APPROVERS-" + Guid.NewGuid().ToString("N"), Name = "Aprobadores del escenario", IsActive = true };
        db.SysGroups.Add(group); await db.SaveChangesAsync();
        return Enumerable.Range(0, count).Select(_ => new ApprovalLevelDefinition { GroupId = group.PublicId }).ToList();
    }
    [Theory]
    [InlineData("TechnicalPlatformId")]
    [InlineData("ObjectPath")]
    [InlineData("Type")]
    [InlineData("ExternalReference")]
    [InlineData("RemediationKey")]
    [InlineData("SupportsAutomaticProvisioning")]
    [InlineData("SupportsAutomaticRemoval")]
    [InlineData("IsCritical")]
    [InlineData("RequiresJustification")]
    [InlineData("RequiresDualApproval")]
    [InlineData("RiskLevel")]
    [InlineData("IsPrivileged")]
    public void TechnicalPermissionDoesNotPersistDuplicatedAuthorityFields(string propertyName)
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TechnicalPermission));

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty(propertyName));
        Assert.Null(typeof(TechnicalPermission).GetProperty(propertyName));
    }

    [Theory]
    [InlineData(typeof(AgileRole))]
    [InlineData(typeof(AgileSquad))]
    [InlineData(typeof(AgileTribe))]
    [InlineData(typeof(LaborRole))]
    [InlineData(typeof(Person))]
    [InlineData(typeof(SoDRule))]
    [InlineData(typeof(SecurityMatrixRow))]
    [InlineData(typeof(TechnicalRoleComposition))]
    [InlineData(typeof(LaborRoleTechnicalRoleRequirement))]
    [InlineData(typeof(LaborRoleTechnicalPermissionRequirement))]
    public void DomainModelDoesNotPersistRiskLevel(Type entityType)
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(entityType);

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty("RiskLevel"));
        Assert.Null(entityType.GetProperty("RiskLevel"));
    }

    [Theory]
    [InlineData(typeof(Person))]
    [InlineData(typeof(SecurityMatrixRow))]
    [InlineData(typeof(TechnicalRoleComposition))]
    [InlineData(typeof(LaborRoleTechnicalRoleRequirement))]
    [InlineData(typeof(LaborRoleTechnicalPermissionRequirement))]
    public void ContextAndRelationshipEntitiesDoNotPersistDuplicatedCriticality(Type entityType)
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(entityType);

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty("Criticality"));
        Assert.Null(entityType.GetProperty("Criticality"));
    }

    [Theory]
    [InlineData(typeof(LaborRoleTechnicalRoleRequirement))]
    [InlineData(typeof(LaborRoleTechnicalPermissionRequirement))]
    public void LaborRoleTechnicalRequirementsOnlyPersistTheirRelationshipAndLifecycleFields(Type entityType)
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(entityType);

        Assert.NotNull(entity);
        foreach (var propertyName in new[]
                 {
                     "Status",
                     "Source",
                     "Notes",
                     "TechnicalPlatformId",
                     "BusinessApplicationId",
                     "ConnectorId",
                     "SourceMatrixVersionId",
                     "IsRequired",
                     "IsAllowed",
                     "IsForbidden"
                 })
        {
            Assert.Null(entity!.FindProperty(propertyName));
            Assert.Null(entityType.GetProperty(propertyName));
        }

        Assert.NotNull(entity!.FindProperty("IsDeleted"));
    }

    [Fact]
    public void InitialSchemaDoesNotCreateRetiredLaborRoleTechnicalRequirementColumns()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        var retiredProperties = new[]
        {
            "Status",
            "Source",
            "Notes",
            "TechnicalPlatformId",
            "BusinessApplicationId",
            "ConnectorId",
            "SourceMatrixVersionId",
            "IsRequired",
            "IsAllowed",
            "IsForbidden"
        };

        foreach (var tableName in new[]
                 {
                     "LaborRoleTechnicalRoleRequirement",
                     "LaborRoleTechnicalPermissionRequirement"
                 })
        {
            var start = migration.IndexOf($"name: \"{tableName}\"", StringComparison.Ordinal);
            var end = migration.IndexOf("constraints: table =>", start, StringComparison.Ordinal);

            Assert.True(start >= 0 && end > start, $"No se encontró la definición inicial de {tableName}.");
            var tableDefinition = migration[start..end];
            foreach (var propertyName in retiredProperties)
                Assert.DoesNotContain($"{propertyName} = table.Column", tableDefinition, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("ExternalReference")]
    [InlineData("RemediationKey")]
    [InlineData("SupportsAutomaticProvisioning")]
    [InlineData("SupportsAutomaticRemoval")]
    [InlineData("RoleType")]
    public void TechnicalRoleDoesNotPersistPermissionExecutionAuthority(string propertyName)
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TechnicalRole));

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty(propertyName));
        Assert.Null(typeof(TechnicalRole).GetProperty(propertyName));
    }

    [Fact]
    public void TechnicalRoleSeparatesLogicalCodeUniquenessFromPhysicalDestinationUniqueness()
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TechnicalRole));

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty("TechnicalPlatformId"));
        Assert.Null(typeof(TechnicalRole).GetProperty("TechnicalPlatformId"));
        foreach (var propertyName in new[]
                 {
                     nameof(TechnicalRole.BusinessApplicationId),
                     nameof(TechnicalRole.ConnectorId)
                 })
        {
            var property = entity.FindProperty(propertyName);
            Assert.NotNull(property);
            Assert.True(property!.IsNullable);
            Assert.Equal(typeof(long?), typeof(TechnicalRole).GetProperty(propertyName)!.PropertyType);
            Assert.Contains(entity.GetForeignKeys(), foreignKey =>
                foreignKey.Properties.Count == 1 && foreignKey.Properties[0].Name == propertyName);
        }

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(TechnicalRole.BusinessApplicationId),
                nameof(TechnicalRole.ConnectorId),
                nameof(TechnicalRole.Code)
            }) && index.GetFilter() == "[MaterializationMode] = N'PlatformEntitlement'");
        Assert.Contains(entity.GetIndexes(), index => index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(TechnicalRole.Code) })
            && index.GetFilter() == "[MaterializationMode] = N'LogicalContainer'");
        Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_TechnicalRole_PhysicalDestination"
            && constraint.Sql.Contains("[BusinessApplicationId] IS NULL", StringComparison.Ordinal)
            && constraint.Sql.Contains("[ConnectorId] IS NOT NULL", StringComparison.Ordinal));
    }

    [Fact]
    public void TechnicalAccessResourceOwnsExternalIdentityAndPhysicalRolesCanReferenceIt()
    {
        using var db = CreateDbContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        var resource = model.FindEntityType(typeof(TechnicalAccessResource));
        var permission = model.FindEntityType(typeof(TechnicalPermission));
        var role = model.FindEntityType(typeof(TechnicalRole));

        Assert.NotNull(resource);
        Assert.NotNull(permission);
        Assert.NotNull(role);
        Assert.Equal(64, resource!.FindProperty(nameof(TechnicalAccessResource.ResourceType))!.GetMaxLength());
        Assert.Contains(resource.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_TechnicalAccessResource_ResourceType"
            && constraint.Sql.Contains("N'PlatformRole'", StringComparison.Ordinal)
            && constraint.Sql.Contains("N'ActiveDirectoryGroup'", StringComparison.Ordinal));
        Assert.Equal(512, resource.FindProperty(nameof(TechnicalAccessResource.ExternalReference))!.GetMaxLength());
        Assert.Equal(64, resource.FindProperty(nameof(TechnicalAccessResource.ExternalReferenceType))!.GetMaxLength());
        Assert.Equal(256, resource.FindProperty(nameof(TechnicalAccessResource.ExternalScope))!.GetMaxLength());
        Assert.Equal(2048, resource.FindProperty(nameof(TechnicalAccessResource.ResourcePath))!.GetMaxLength());
        Assert.True(resource.FindProperty(nameof(TechnicalAccessResource.ResourcePath))!.IsNullable);
        Assert.Equal(512, resource.FindProperty(nameof(TechnicalAccessResource.ResolvedExternalReference))!.GetMaxLength());
        Assert.Equal(64, resource.FindProperty(nameof(TechnicalAccessResource.ResolvedExternalReferenceType))!.GetMaxLength());
        Assert.Equal(2048, resource.FindProperty(nameof(TechnicalAccessResource.ResolvedResourcePath))!.GetMaxLength());
        Assert.True(resource.FindProperty(nameof(TechnicalAccessResource.ResolvedResourcePath))!.IsNullable);
        Assert.Contains(resource.GetIndexes(), index =>
            index.IsUnique
            && index.GetFilter() == "[IsDeleted] = 0 AND [ResolvedExternalReference] <> N''"
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(TechnicalAccessResource.TechnicalConnectionId),
                nameof(TechnicalAccessResource.ResolvedExternalReferenceType),
                nameof(TechnicalAccessResource.ResolvedExternalReference)
            }));

        Assert.Contains(permission!.GetForeignKeys(), foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(TechnicalPermission.TechnicalAccessResourceId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalAccessResource));
        Assert.Contains(role!.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(TechnicalRole.TechnicalAccessResourceId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalAccessResource));
    }

    [Fact]
    public void TechnicalPermissionOperationDefinesOneActiveOperationOfEachTypePerPermission()
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TechnicalPermissionOperation));

        Assert.NotNull(entity);
        Assert.Equal("TechnicalPermissionOperation", entity!.GetTableName());
        Assert.Equal(32, entity.FindProperty(nameof(TechnicalPermissionOperation.OperationType))!.GetMaxLength());
        Assert.Equal(32, entity.FindProperty(nameof(TechnicalPermissionOperation.ExecutionMode))!.GetMaxLength());
        Assert.Equal(64, entity.FindProperty(nameof(TechnicalPermissionOperation.IdempotencyMode))!.GetMaxLength());
        Assert.Equal(64, entity.FindProperty(nameof(TechnicalPermissionOperation.Status))!.GetMaxLength());
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.GetFilter() == "[IsDeleted] = 0"
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(TechnicalPermissionOperation.TechnicalPermissionId),
                    nameof(TechnicalPermissionOperation.OperationType)
                }));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPermission));

        Assert.Equal("Query", TechnicalPermissionOperationTypes.Query);
        Assert.Equal("Grant", TechnicalPermissionOperationTypes.Grant);
        Assert.Equal("Revoke", TechnicalPermissionOperationTypes.Revoke);
        Assert.Equal("Verify", TechnicalPermissionOperationTypes.Verify);
        Assert.Equal("Rollback", TechnicalPermissionOperationTypes.Rollback);
        Assert.Equal("InheritConnector", TechnicalPermissionExecutionModes.InheritConnector);
        Assert.Equal("Automatic", TechnicalPermissionExecutionModes.Automatic);
        Assert.Equal("Unavailable", TechnicalPermissionExecutionModes.Unavailable);
        Assert.Equal("None", TechnicalPermissionIdempotencyModes.None);
        Assert.Equal("Executor", TechnicalPermissionIdempotencyModes.Executor);
    }

    [Fact]
    public void TechnicalOperationsDoNotReuseDeletedRowsOrAlterStatusWhenSoftDeleted()
    {
        var root = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "TechnicalAccessModelService.cs"));

        Assert.DoesNotContain("_db.TechnicalPermissionOperations.IgnoreQueryFilters()", service, StringComparison.Ordinal);
        Assert.DoesNotContain("operation.IsDeleted = false;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("operation.DeletedAt = null;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("candidate.Status = \"Inactive\";", service, StringComparison.Ordinal);
        Assert.DoesNotContain("duplicate.Status = \"Inactive\";", service, StringComparison.Ordinal);
        Assert.DoesNotContain("obsolete.Status = \"Inactive\";", service, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("function", TechnicalAccessResourceTypes.Function)]
    [InlineData("SCREEN", TechnicalAccessResourceTypes.Screen)]
    [InlineData("Transaction", TechnicalAccessResourceTypes.Transaction)]
    [InlineData("PlatformRole", TechnicalAccessResourceTypes.PlatformRole)]
    [InlineData("ActiveDirectoryGroup", TechnicalAccessResourceTypes.ActiveDirectoryGroup)]
    public void TechnicalAccessResourceTypeCatalogNormalizesSupportedValues(
        string value,
        string expected
    )
    {
        Assert.Equal(expected, TechnicalAccessResourceTypes.Normalize(value));
    }

    [Theory]
    [InlineData("SqlDatabaseRole")]
    [InlineData("LocalGroup")]
    public void TechnicalAccessResourceTypeCatalogRejectsUnsupportedValues(string value)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            TechnicalAccessResourceTypes.Normalize(value));

        Assert.Contains("no está admitido", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ActiveDirectoryConnectorOnlyAcceptsDirectoryGroupMembership()
    {
        Assert.Equal(
            "AdGroupMembership",
            ConnectorOperationConfigurationService.NormalizePermissionAction(
                TechnicalConnectionTypes.ActiveDirectoryLdap,
                null));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ConnectorOperationConfigurationService.NormalizePermissionAction(
                TechnicalConnectionTypes.ActiveDirectoryLdap,
                "LocalGroupMembership"));

        Assert.Contains("no es compatible", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalRoleOperationSeparatesConfigurationSourceFromExecutionMode()
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TechnicalRoleOperation));

        Assert.NotNull(entity);
        Assert.Equal(32, entity!.FindProperty(nameof(TechnicalRoleOperation.ConfigurationSource))!.GetMaxLength());
        Assert.True(entity.FindProperty(nameof(TechnicalRoleOperation.ExecutionMode))!.IsNullable);
        Assert.Equal(32, entity.FindProperty(nameof(TechnicalRoleOperation.TargetScope))!.GetMaxLength());
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.GetFilter() == "[IsDeleted] = 0"
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(TechnicalRoleOperation.TechnicalRoleId),
                nameof(TechnicalRoleOperation.OperationType)
            }));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole));
        Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_TechnicalRoleOperation_ConfigurationSource");
        Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_TechnicalRoleOperation_SourceMode");
    }

    [Fact]
    public void ConnectorOperationConfigurationDefinesOneActiveDefaultPerOperation()
    {
        using var db = CreateDbContext();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ConnectorOperationConfiguration));

        Assert.NotNull(entity);
        Assert.Equal("ConnectorOperationConfiguration", entity!.GetTableName());
        Assert.Null(entity.FindProperty("TargetKind"));
        Assert.Equal(32, entity.FindProperty(nameof(ConnectorOperationConfiguration.OperationType))!.GetMaxLength());
        Assert.Equal(32, entity.FindProperty(nameof(ConnectorOperationConfiguration.ExecutionMode))!.GetMaxLength());
        Assert.Equal(64, entity.FindProperty(nameof(ConnectorOperationConfiguration.IdempotencyMode))!.GetMaxLength());
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.GetFilter() == "[IsDeleted] = 0"
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
                {
                    nameof(ConnectorOperationConfiguration.ConnectorId),
                    nameof(ConnectorOperationConfiguration.OperationType)
                }));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(Connector));
        Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_ConnectorOperationConfiguration_TimeoutSeconds");
        Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_ConnectorOperationConfiguration_MaxRetries");
        Assert.DoesNotContain(entity.GetCheckConstraints(), constraint => constraint.Name == "CK_ConnectorOperationConfiguration_TargetKind");
    }

    [Fact]
    public void AccessGovernancePolicyOwnsJustificationEvidenceAndApprovalCount()
    {
        using var db = CreateDbContext();
        var model = db.GetService<IDesignTimeModel>().Model;
        var entity = model.FindEntityType(typeof(AccessGovernancePolicy));
        var remediationTask = model.FindEntityType(typeof(AccessRemediationTask));
        var remediationApproval = model.FindEntityType(typeof(AccessRemediationApproval));

        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty("RequiresJustification"));
        Assert.NotNull(entity.FindProperty(nameof(AccessGovernancePolicy.RequiredApprovalCount)));
        Assert.NotNull(entity.FindProperty(nameof(AccessGovernancePolicy.RequiresEvidence)));
        Assert.NotNull(entity.FindProperty(nameof(AccessGovernancePolicy.ConnectorId)));
        Assert.Null(entity.FindProperty("RequiresDualApproval"));
        Assert.Contains(entity.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_AccessGovernancePolicy_RequiredApprovalCount");
        Assert.Contains(entity.GetCheckConstraints(), constraint =>
            constraint.Name == "CK_AccessGovernancePolicy_SingleTechnicalTarget");
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPlatform));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(BusinessApplication));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(Connector));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole));
        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            !foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPermission));
        foreach (var foreignKeyProperty in new[]
                 {
                     nameof(AccessGovernancePolicy.TechnicalPlatformId),
                     nameof(AccessGovernancePolicy.BusinessApplicationId),
                     nameof(AccessGovernancePolicy.ConnectorId),
                     nameof(AccessGovernancePolicy.TechnicalRoleId),
                     nameof(AccessGovernancePolicy.TechnicalPermissionId)
                 })
        {
            Assert.Contains(entity.GetIndexes(), index =>
                index.GetFilter() is null
                && index.Properties.Select(property => property.Name).SequenceEqual(new[] { foreignKeyProperty }));
        }
        Assert.NotNull(remediationTask!.FindProperty(nameof(AccessRemediationTask.RequiredApprovalCount)));
        Assert.NotNull(remediationTask.FindProperty(nameof(AccessRemediationTask.ApprovalCount)));
        Assert.NotNull(remediationTask.FindProperty(nameof(AccessRemediationTask.Justification)));
        Assert.Equal(64, remediationTask.FindProperty(nameof(AccessRemediationTask.EffectiveOperationHash))!.GetMaxLength());
        Assert.NotNull(remediationTask.FindProperty(nameof(AccessRemediationTask.EffectiveOperationSnapshotJson)));
        Assert.NotNull(remediationApproval);
        Assert.Contains(remediationApproval!.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(AccessRemediationApproval.AccessRemediationTaskId),
                nameof(AccessRemediationApproval.ApproverSysUserId)
            }));
    }

    [Fact]
    public async Task EffectiveGovernancePolicyUsesOnlyTheMostSpecificPolicy()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("access-governance-policy-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        db.TechnicalConnections.Add(new TechnicalConnection
        {
            Id = 60,
            Code = "TECH-AD-TEST",
            Name = "Acceso Active Directory",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = 10
        });
        db.Connectors.Add(new Connector
        {
            Id = 30,
            Code = "AD_TEST",
            Name = "Active Directory",
            TechnicalConnectionId = 60
        });
        db.TechnicalPermissions.Add(new TechnicalPermission
        {
            Id = 40,
            Code = "PERM_TEST",
            Name = "Permiso crítico",
            BusinessApplicationId = 20,
            ConnectorId = 30,
            TechnicalAccessResourceId = 50,
            Action = "AdGroupMembership",
            Criticality = "High"
        });
        db.AccessGovernancePolicies.AddRange(
            new AccessGovernancePolicy { Id = 1, Code = "GLOBAL", Name = "Global", RequiredApprovalCount = 1, ApprovalLevels = await LevelsAsync(db, 1), Status = "Active" },
            new AccessGovernancePolicy { Id = 2, Code = "PLATFORM", Name = "Plataforma", TechnicalPlatformId = 10, RequiresEvidence = true, Status = "Active" },
            new AccessGovernancePolicy { Id = 3, Code = "APPLICATION", Name = "Aplicación", BusinessApplicationId = 20, RequiredApprovalCount = 2, ApprovalLevels = await LevelsAsync(db, 2), Status = "Active" },
            new AccessGovernancePolicy { Id = 4, Code = "PERMISSION", Name = "Permiso específico", TechnicalPermissionId = 40, RequiredApprovalCount = 3, ApprovalLevels = await LevelsAsync(db, 3), Status = "Active" },
            new AccessGovernancePolicy { Id = 5, PublicId = Guid.Parse("00000000-0000-0000-0000-000000000005"), Code = "CRITICALITY", Name = "Sólo criticidad crítica", MinimumCriticality = "Critical", RequiredApprovalCount = 9, ApprovalLevels = await LevelsAsync(db, 9), Status = "Active" },
            new AccessGovernancePolicy { Id = 6, PublicId = Guid.Parse("00000000-0000-0000-0000-000000000006"), Code = "HIGH_CRITICALITY", Name = "Criticidad alta", MinimumCriticality = "High", RequiredApprovalCount = 6, ApprovalLevels = await LevelsAsync(db, 6), Status = "Active" });
        await db.SaveChangesAsync();

        var effective = await new AccessGovernancePolicyService(db)
            .ResolveForTechnicalPermissionAsync(40, "Grant");

        Assert.StartsWith("Permiso específico", effective.EffectivePolicyName);
        Assert.True(effective.RequiresJustification);
        Assert.Equal(3, effective.RequiredApprovalCount);
        Assert.False(effective.RequiresEvidence);
        Assert.DoesNotContain(Guid.Parse("00000000-0000-0000-0000-000000000005"), effective.PolicyIds);
        Assert.DoesNotContain(Guid.Parse("00000000-0000-0000-0000-000000000006"), effective.PolicyIds);
        Assert.Single(effective.PolicyIds);
    }

    [Fact]
    public async Task EffectiveGovernancePolicySupportsPhysicalRoleWithoutPermissions()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("access-governance-role-policy-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        db.TechnicalConnections.Add(new TechnicalConnection
        {
            Id = 60,
            Code = "TECH-AD-ROLE-TEST",
            Name = "Acceso Active Directory",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = 10
        });
        db.Connectors.Add(new Connector
        {
            Id = 30,
            Code = "AD_ROLE_TEST",
            Name = "Active Directory",
            TechnicalConnectionId = 60
        });
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 40,
            Code = "ROLE_TEST",
            Name = "Rol físico crítico",
            BusinessApplicationId = 20,
            ConnectorId = 30,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            Criticality = "High"
        });
        db.AccessGovernancePolicies.AddRange(
            new AccessGovernancePolicy { Id = 1, PublicId = Guid.Parse("00000000-0000-0000-0000-000000000001"), Code = "GLOBAL_ROLE", Name = "Global", RequiredApprovalCount = 1, ApprovalLevels = await LevelsAsync(db, 1), Status = "Active" },
            new AccessGovernancePolicy { Id = 2, PublicId = Guid.Parse("00000000-0000-0000-0000-000000000002"), Code = "ROLE", Name = "Rol específico", TechnicalRoleId = 40, RequiredApprovalCount = 4, ApprovalLevels = await LevelsAsync(db, 4), RequiresEvidence = true, Status = "Active" },
            new AccessGovernancePolicy { Id = 3, Code = "OTHER_ROLE", Name = "Otro rol", TechnicalRoleId = 41, RequiredApprovalCount = 8, ApprovalLevels = await LevelsAsync(db, 8), Status = "Active" },
            new AccessGovernancePolicy { Id = 4, Code = "PERMISSION_ONLY", Name = "Sólo permiso", TechnicalPermissionId = 50, RequiredApprovalCount = 9, ApprovalLevels = await LevelsAsync(db, 9), Status = "Active" },
            new AccessGovernancePolicy { Id = 5, Code = "ACTION_ONLY", Name = "Sólo acción de permiso", TechnicalAction = "AdGroupMembership", RequiredApprovalCount = 7, ApprovalLevels = await LevelsAsync(db, 7), Status = "Active" });
        await db.SaveChangesAsync();

        var effective = await new AccessGovernancePolicyService(db)
            .ResolveForTechnicalRoleAsync(40, "Grant");

        Assert.StartsWith("Rol específico", effective.EffectivePolicyName);
        Assert.True(effective.RequiresJustification);
        Assert.Equal(4, effective.RequiredApprovalCount);
        Assert.True(effective.RequiresEvidence);
        Assert.Equal(
            new[]
            {
                Guid.Parse("00000000-0000-0000-0000-000000000002")
            },
            effective.PolicyIds);
    }

    [Fact]
    public async Task GovernancePolicyPreviewUsesExactConnectorAndItsSpecificRequirements()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("access-governance-preview-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        var technicalPlatform = new TechnicalPlatform { Id = 10, Code = "PLAT-AD", Name = "Active Directory", Status = "Active" };
        var businessApplication = new BusinessApplication { Id = 20, Code = "APP-IAM", Name = "IAM", Status = "Active" };
        var technicalConnection = new TechnicalConnection { Id = 60, Code = "TECH-AD", Name = "Acceso Active Directory compartido", Type = TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalPlatformId = 10 };
        var connector = new Connector { Id = 30, Code = "AD_A", Name = "Directorio A", TechnicalConnectionId = 60 };
        var permission = new TechnicalPermission { Id = 40, Code = "PERM_A", Name = "Permiso A", BusinessApplicationId = 20, ConnectorId = 30, TechnicalAccessResourceId = 50, Action = "AdGroupMembership", Criticality = "High" };
        db.AddRange(technicalPlatform, businessApplication, technicalConnection);
        db.Connectors.AddRange(
            connector,
            new Connector { Id = 31, Code = "AD_B", Name = "Directorio B", TechnicalConnectionId = 60 });
        db.TechnicalPermissions.AddRange(
            permission,
            new TechnicalPermission { Id = 41, Code = "PERM_B", Name = "Permiso B", BusinessApplicationId = 20, ConnectorId = 31, TechnicalAccessResourceId = 51, Action = "AdGroupMembership", Criticality = "High" });
        db.AccessGovernancePolicies.Add(new AccessGovernancePolicy
        {
            Id = 1,
            Code = "GLOBAL",
            Name = "Global",
            RequiredApprovalCount = 1,
            ApprovalLevels = await LevelsAsync(db, 1),
            Status = "Active"
        });
        await db.SaveChangesAsync();

        var preview = await new AccessGovernancePolicyService(db).PreviewAsync(new AccessGovernancePolicy
        {
            Code = "CONNECTOR_A",
            Name = "Conector A",
            ConnectorId = 30,
            RequiredApprovalCount = 4,
            ApprovalLevels = await LevelsAsync(db, 4),
            RequiresEvidence = true,
            AppliesToGrant = true,
            AppliesToRevoke = false
        });

        Assert.Equal(0, preview.MatchingTechnicalRoleCount);
        Assert.Equal(1, preview.MatchingTechnicalPermissionCount);
        Assert.Single(preview.OverlappingPolicies);
        Assert.Equal(1, preview.CurrentGrantRequirements.RequiredApprovalCount);
        Assert.Equal(4, preview.ProposedGrantRequirements.RequiredApprovalCount);
        Assert.True(preview.ProposedGrantRequirements.RequiresJustification);
        Assert.True(preview.ProposedGrantRequirements.RequiresEvidence);
        Assert.False(preview.IsGlobalScope);
        Assert.Contains(preview.Warnings, warning => warning.Code == "OverlappingPolicies");
        Assert.Contains(preview.Warnings, warning => warning.Code == "MoreRestrictiveResult");

        var catalog = await new AccessGovernancePolicyService(db).SearchTechnicalPermissionsAsync(
            "PERM",
            technicalPlatform.PublicId,
            businessApplication.PublicId,
            "ActiveDirectoryLdap",
            connector.PublicId,
            "AdGroupMembership");
        Assert.Single(catalog);
        Assert.Equal(permission.PublicId, catalog[0].TargetId);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    public async Task GovernancePolicyCreationIsInactiveAndGlobalActivationRequiresConfirmation(int approvalCount)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);

        var created = await service.CreateAsync(new AccessGovernancePolicy
        {
            Code = "  politica-global  ",
            Name = "Política global",
            RequiredApprovalCount = approvalCount,
            ApprovalLevels = await LevelsAsync(db, approvalCount),
            Status = "Active"
        });

        Assert.Equal("POLITICA-GLOBAL", created.Code);
        Assert.Equal("Inactive", created.Status);
        Assert.Equal(approvalCount, created.RequiredApprovalCount);

        Assert.True(created.Id > 0);
        await using (var before = fixture.CreateContext())
            Assert.Equal("Inactive", (await before.AccessGovernancePolicies.SingleAsync(x => x.Id == created.Id)).Status);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ActivateByInternalIdAsync(created.Id, false));
        Assert.Contains("confirmar explícitamente", exception.Message, StringComparison.OrdinalIgnoreCase);

        if (approvalCount > 0)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ActivateByInternalIdAsync(created.Id, true));
            var configured = await db.AccessGovernancePolicies.SingleAsync(x => x.Id == created.Id);
            var groupId = (await db.SysGroups.SingleAsync(x => x.PublicId == configured.ApprovalLevels[0].GroupId)).Id;
            var role = new SysRole { Code = SysRoleCodes.Remediator, Name = "Aprobador de acceso", IsActive = true };
            var users = Enumerable.Range(0, approvalCount).Select(index => new SysUser
                { Username = "aprobador" + index, Email = "aprobador" + index + "@example.invalid", DisplayName = "Aprobador " + index, IsActive = true }).ToArray();
            db.Add(role); db.SysUsers.AddRange(users); await db.SaveChangesAsync();
            db.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
            db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = groupId }));
            await db.SaveChangesAsync();
        }
        var activated = await service.ActivateByInternalIdAsync(created.Id, true);
        Assert.NotNull(activated);
        Assert.Equal("Active", activated!.Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Active", (await verify.AccessGovernancePolicies.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ActiveAccessGovernancePolicyCanBeDeletedWithoutDeactivation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        var policy = new AccessGovernancePolicy
        {
            Code = "POLITICA-ACTIVA",
            Name = "Política activa",
            Status = "Active"
        };
        db.AccessGovernancePolicies.Add(policy);
        await db.SaveChangesAsync();

        Assert.True(await service.DeleteByInternalIdAsync(policy.Id));
        await using var verify = fixture.CreateContext();
        var deleted = await verify.AccessGovernancePolicies.IgnoreQueryFilters().SingleAsync();
        Assert.True(deleted.IsDeleted);
        Assert.Equal("Active", deleted.Status);
        Assert.False(await verify.AuditLogs.AnyAsync(x => x.TargetEntityPublicId == policy.PublicId && x.Action == "Deactivate"));
    }

    [Fact]
    public void InitialSchemaContainsTheNewResourceIdentityAndPermissionOperations()
    {
        var migration = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        Assert.Contains("name: \"TechnicalPermissionOperation\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"ConnectorOperationConfiguration\"", migration, StringComparison.Ordinal);
        Assert.Contains("IX_ConnectorOperationConfiguration_ConnectorId_OperationType", migration, StringComparison.Ordinal);
        Assert.Contains("ExternalReference = table.Column<string>(type: \"nvarchar(512)\"", migration, StringComparison.Ordinal);
        Assert.Contains("ExternalReferenceType = table.Column<string>(type: \"nvarchar(64)\"", migration, StringComparison.Ordinal);
        Assert.Contains("ExternalScope = table.Column<string>(type: \"nvarchar(256)\"", migration, StringComparison.Ordinal);
        Assert.Contains("ResourcePath = table.Column<string>(type: \"nvarchar(2048)\"", migration, StringComparison.Ordinal);
        Assert.Contains("ResourceType = table.Column<string>(type: \"nvarchar(64)\", maxLength: 64", migration, StringComparison.Ordinal);
        Assert.Contains("CK_TechnicalAccessResource_ResourceType", migration, StringComparison.Ordinal);
        Assert.Contains("TechnicalAccessResourceId = table.Column<long>(type: \"bigint\", nullable: false)", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalPermissionOperation_TechnicalPermission_TechnicalPermissionId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_TechnicalPermissionOperation_TechnicalPermissionId_OperationType", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"AccessGovernancePolicy\"", migration, StringComparison.Ordinal);
        Assert.Contains("RequiredApprovalCount = table.Column<int>(type: \"int\"", migration, StringComparison.Ordinal);
        Assert.Contains("CK_AccessGovernancePolicy_RequiredApprovalCount", migration, StringComparison.Ordinal);
        Assert.Contains("CK_AccessGovernancePolicy_SingleTechnicalTarget", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessGovernancePolicy_TechnicalRole_TechnicalRoleId", migration, StringComparison.Ordinal);
        Assert.Contains("ConnectorId = table.Column<long>(type: \"bigint\", nullable: true)", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessGovernancePolicy_Connector_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_AccessGovernancePolicy_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("MinimumCriticality = table.Column<string>", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("MinimumRiskLevel = table.Column", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("RiskLevel = table.Column", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("PrivilegedOnly = table.Column", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"AccessRemediationApproval\"", migration, StringComparison.Ordinal);
        Assert.Contains("CK_AccessRemediationTask_RequiredApprovalCount", migration, StringComparison.Ordinal);
        Assert.Contains("EffectiveOperationHash = table.Column<string>(type: \"nvarchar(64)\"", migration, StringComparison.Ordinal);

        var permissionTableIndex = migration.IndexOf("name: \"TechnicalPermission\"", StringComparison.Ordinal);
        var nextTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", permissionTableIndex + 1, StringComparison.Ordinal);
        Assert.True(permissionTableIndex >= 0 && nextTableIndex > permissionTableIndex);
        var permissionTable = migration[permissionTableIndex..nextTableIndex];
        Assert.DoesNotContain("TechnicalPlatformId = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("ObjectPath = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("ExternalReference = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("RemediationKey = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("SupportsAutomaticProvisioning = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("IsCritical = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("RequiresDualApproval = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("RiskLevel = table.Column", permissionTable, StringComparison.Ordinal);
        Assert.DoesNotContain("IsPrivileged = table.Column", permissionTable, StringComparison.Ordinal);

        var roleTableIndex = migration.IndexOf("name: \"TechnicalRole\"", StringComparison.Ordinal);
        var nextRoleTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", roleTableIndex + 1, StringComparison.Ordinal);
        Assert.True(roleTableIndex >= 0 && nextRoleTableIndex > roleTableIndex);
        var roleTable = migration[roleTableIndex..nextRoleTableIndex];
        Assert.DoesNotContain("ExternalReference = table.Column", roleTable, StringComparison.Ordinal);
        Assert.DoesNotContain("RemediationKey = table.Column", roleTable, StringComparison.Ordinal);
        Assert.DoesNotContain("SupportsAutomaticProvisioning = table.Column", roleTable, StringComparison.Ordinal);
        Assert.DoesNotContain("SupportsAutomaticRemoval = table.Column", roleTable, StringComparison.Ordinal);
        Assert.DoesNotContain("RoleType = table.Column", roleTable, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalPlatformId = table.Column", roleTable, StringComparison.Ordinal);
        Assert.Contains("BusinessApplicationId = table.Column<long>(type: \"bigint\", nullable: true)", roleTable, StringComparison.Ordinal);
        Assert.Contains("ConnectorId = table.Column<long>(type: \"bigint\", nullable: true)", roleTable, StringComparison.Ordinal);
        Assert.Contains("CK_TechnicalRole_PhysicalDestination", roleTable, StringComparison.Ordinal);
    }

    [Fact]
    public void PermissionModelAndRuntimeUsePermissionOperationsAsTheirAuthority()
    {
        var root = FindRepositoryRoot();
        var modelService = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "TechnicalAccessModelService.cs"));
        var runtime = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "AccessImpactService.cs"));
        var executorSelector = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "AccessImpactExecutorSelector.cs"));
        var contracts = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "TechnicalAccess",
            "SaveTechnicalPermissionModelRequest.cs"));
        var connectorOperations = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Operations",
            "ConnectorOperationConfigurationService.cs"));

        Assert.Contains("_db.TechnicalPermissionOperations", modelService, StringComparison.Ordinal);
        Assert.Contains("UpsertOperationsAsync(permission, operationRequests", modelService, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.PlatformOperationCommandDefinitions", modelService, StringComparison.Ordinal);
        Assert.Contains("IReadOnlyList<TechnicalPermissionOperationModel>? Operations", contracts, StringComparison.Ordinal);

        Assert.Contains("var configuredOperations = await _db.TechnicalPermissionOperations", runtime, StringComparison.Ordinal);
        Assert.Contains("BuildRuntimeCommand(permission, configuredOperations", runtime, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionExecutors", executorSelector, StringComparison.Ordinal);
        Assert.Contains("BuildEffectiveOperationSnapshot", runtime, StringComparison.Ordinal);
        Assert.Contains("PreOperationQuery = queryCommand is null ? null", runtime, StringComparison.Ordinal);
        Assert.Contains("Verification = requiresIndependentVerification", runtime, StringComparison.Ordinal);
        Assert.Contains("Rollback = requiresIndependentVerification", runtime, StringComparison.Ordinal);
        // La continuidad de aprobaciones ante mantenimiento autorizado se valida con los casos funcionales de configuración.
        Assert.Contains("[TechnicalConnectionTypes.SqlServer] = AccessImpactExecutorKind.SqlServer", executorSelector, StringComparison.Ordinal);
        Assert.Contains("[TechnicalConnectionTypes.CommandLine] = AccessImpactExecutorKind.CommandLine", executorSelector, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.CommandLine => await ExecuteCommandLineAsync", runtime, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_OPERATION_INPUT", runtime, StringComparison.Ordinal);
        Assert.Contains("psi.ArgumentList.Add(argument)", runtime, StringComparison.Ordinal);
        Assert.Contains("process.Kill(entireProcessTree: true)", runtime, StringComparison.Ordinal);
        Assert.Contains("timeout.CancelAfter", runtime, StringComparison.Ordinal);
        Assert.Contains("ExecutePlatformWithRetryAsync", runtime, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionIdempotencyModes.Executor", runtime, StringComparison.Ordinal);
        Assert.Contains("RequiresIndependentPermissionVerification", runtime, StringComparison.Ordinal);
        Assert.Contains("ejecutó Verify, pero no devolvió verified=true", runtime, StringComparison.Ordinal);
        Assert.Contains("PlatformExecutionResult.VerificationFailed", runtime, StringComparison.Ordinal);
        Assert.Contains("result.StructuredOutputJson", runtime, StringComparison.Ordinal);
        Assert.Contains("La consulta previa del estado falló; no se ejecutó la modificación.", runtime, StringComparison.Ordinal);
        Assert.Contains("TryApplyPreviousPermissionState(payload, queryResult.StructuredOutputJson", runtime, StringComparison.Ordinal);
        Assert.Contains("&& (!requiresIndependentVerification || hasProductiveQuery)", runtime, StringComparison.Ordinal);
        Assert.Contains("Rollback ejecutado y verificado mediante una nueva consulta del estado anterior.", runtime, StringComparison.Ordinal);
        Assert.Contains("TryConfirmExpectedPermissionState", runtime, StringComparison.Ordinal);
        Assert.Contains("\"RollbackVerification\"", runtime, StringComparison.Ordinal);
        var queryExecutionIndex = runtime.IndexOf("if (canExecute && hasProductiveQuery", StringComparison.Ordinal);
        var permissionChangeIndex = queryExecutionIndex < 0
            ? -1
            : runtime.IndexOf("var executionResult = stateAlreadySatisfied", queryExecutionIndex, StringComparison.Ordinal);
        Assert.True(queryExecutionIndex >= 0 && queryExecutionIndex < permissionChangeIndex);
        Assert.Contains("var stateAlreadySatisfied = canExecute && hasProductiveQuery && queryCommand is not null", runtime, StringComparison.Ordinal);
        Assert.Contains("normalizedOperation == TechnicalPermissionOperationTypes.Revoke && payload.GetValueOrDefault(\"previousStatus\") == \"Absent\"", runtime, StringComparison.Ordinal);
        Assert.Contains("normalizedOperation == TechnicalPermissionOperationTypes.Grant && payload.GetValueOrDefault(\"previousStatus\") == \"Present\"", runtime, StringComparison.Ordinal);
        Assert.Contains("FailureCode: AccessRemediationFailureCodes.ObservationFailed", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("Status = \"PendingObservation\"", runtime, StringComparison.Ordinal);
        Assert.Contains("psi.ArgumentList.Add(\"AllSigned\")", runtime, StringComparison.Ordinal);
        var powerShellExecutor = runtime[
            runtime.IndexOf("internal static async Task<PlatformExecutionResult> ExecutePowerShellAsync", StringComparison.Ordinal)..
            runtime.IndexOf("internal static async Task<PlatformExecutionResult> ExecuteCommandLineAsync", StringComparison.Ordinal)];
        Assert.DoesNotContain("psi.ArgumentList.Add(\"Bypass\")", powerShellExecutor, StringComparison.Ordinal);
        Assert.Contains("ValidateCommandLineDefinition(clean)", connectorOperations, StringComparison.Ordinal);
        Assert.Contains("ValidateRetryConfiguration(row.MaxRetries, row.IdempotencyMode)", connectorOperations, StringComparison.Ordinal);
        Assert.Contains("NormalizeIdempotencyMode(operation.IdempotencyMode)", modelService, StringComparison.Ordinal);
        Assert.Contains("ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectorType, operation.CommandTemplate)", modelService, StringComparison.Ordinal);
        Assert.Contains("connector.TechnicalConnection.Type is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc or TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine", connectorOperations, StringComparison.Ordinal);
        Assert.DoesNotContain("PlatformExecutionResult.TaskOnly", runtime, StringComparison.Ordinal);
        Assert.Contains("IsDryRun = request.DryRun || !canExecute", runtime, StringComparison.Ordinal);
        Assert.Contains("var grantSql = EffectiveTemplate(command?.GrantCommandTemplate, \"grantCommandTemplate\");", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "x.TechnicalPermissionId == permission.Id)\r\n            .Where(x => x.Operation == normalizedOperation",
            runtime,
            StringComparison.Ordinal);
    }

    private void FunctionalAccessFrontendEditsPermissionOperationsWithoutAnAggregateCommand()
    {
        var root = FindRepositoryRoot();
        var types = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "functionalAccessTypes.ts"));
        var model = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "functionalAccessModel.ts"));
        var form = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "components", "FunctionalAccessForms.tsx"));
        var applicationHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "hooks", "useApplicationTechnicalPermissions.ts"));
        var applicationRoleHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "hooks", "useApplicationTechnicalRoles.ts"));
        var functionalHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "hooks", "useFunctionalAccessCatalog.ts"));
        var enterprisePicker = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "catalog", "EnterpriseLookupPicker.tsx"));
        var connectorForm = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "ConnectorEditorForm.tsx"));
        var nativeOperationsEditor = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "ConnectorNativeOperationsEditor.tsx"));
        var executionFields = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "OperationExecutionFields.tsx"));
        var connectorTypes = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "connectorTypes.ts"));
        var connectorModel = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "connectorModel.ts"));
        var connectorHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "hooks", "useConnectorsPage.ts"));
        var styles = File.ReadAllText(Path.Combine(root, "frontend", "src", "app", "styles.css"));
        var technicalAccessService = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs"));
        var technicalAccessController = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers", "TechnicalAccessModelsController.cs"));
        var roleComposition = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Domain", "Entities", "Access", "TechnicalRoleComposition.cs"));
        var applicationCommands = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "domain", "applicationCommandStrategies.ts"));
        var applicationPermissionModel = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "domain", "applicationTechnicalPermissionModel.ts"));
        var applicationPermissionDialog = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "components", "FunctionalAccessForms.tsx"));
        var applicationRoleDialog = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "components", "FunctionalAccessForms.tsx"));
        var resourceTypeCatalog = File.ReadAllText(Path.Combine(root, "frontend", "src", "shared", "constants", "technicalAccessResourceTypes.ts"));
        var adminResourceConfigs = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "admin", "resourceConfigs.ts"));
        var demoData = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs"));
        var legacyApplicationCommandsPath = Path.Combine(root, "frontend", "src", "features", "business-applications", "services", "businessApplicationOperationCommands.ts");

        Assert.Contains("operations: TechnicalPermissionOperationModel[]", types, StringComparison.Ordinal);
        Assert.DoesNotContain("command: CommandModel", types, StringComparison.Ordinal);
        Assert.DoesNotContain("name: string; type: string;", types, StringComparison.Ordinal);
        Assert.Contains("emptyOperations", model, StringComparison.Ordinal);
        Assert.Contains("emptyRoleOperations", model, StringComparison.Ordinal);
        Assert.Contains("Operaciones del Permiso Técnico", form, StringComparison.Ordinal);
        Assert.Contains("Sólo contenedor lógico", form, StringComparison.Ordinal);
        Assert.Contains("Acceso físico de la plataforma", form, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalRoleRelationControl", form, StringComparison.Ordinal);
        Assert.DoesNotContain("renderSelectedItemAction", form, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root, "frontend", "src", "features", "functional-access", "components", "TechnicalRoleRelationControl.tsx")));
        Assert.Contains("Sin Permisos directos. Esto es válido.", form, StringComparison.Ordinal);
        Assert.Contains("Personalizar", form, StringComparison.Ordinal);
        Assert.Contains("No disponible", form, StringComparison.Ordinal);
        Assert.DoesNotContain("targetKind=TechnicalRole", functionalHook, StringComparison.Ordinal);
        Assert.DoesNotContain("roleOperationConfigurations: ConnectorOperationConfiguration[]", connectorTypes, StringComparison.Ordinal);
        Assert.Contains("operationDefaultsForType(form.type)", nativeOperationsEditor, StringComparison.Ordinal);
        Assert.DoesNotContain("targetKind=TechnicalPermission", connectorHook, StringComparison.Ordinal);
        Assert.DoesNotContain("targetKind=TechnicalRole", connectorHook, StringComparison.Ordinal);
        Assert.Contains("operationConfigurations: operationConfigurations.every", connectorHook, StringComparison.Ordinal);
        Assert.DoesNotContain("roleOperationConfigurations: roleOperationConfigurations.every", connectorHook, StringComparison.Ordinal);
        Assert.Contains("<ConnectorNativeOperationsEditor", connectorForm, StringComparison.Ordinal);
        Assert.Contains("<ConnectorMechanismsEditor", connectorForm, StringComparison.Ordinal);
        Assert.Contains("roleRelations:", functionalHook, StringComparison.Ordinal);
        Assert.Contains("technicalRoleDraft.materializationMode === 'PlatformEntitlement'", functionalHook, StringComparison.Ordinal);
        Assert.Contains("operations: value.materializationMode === 'PlatformEntitlement' ? operations : []", functionalHook, StringComparison.Ordinal);
        Assert.Contains("Una operación idempotente puede repetirse", executionFields, StringComparison.Ordinal);
        Assert.Contains("Query debe devolver permissionPresent booleano", form, StringComparison.Ordinal);
        Assert.Contains("Rollback recibe previousStatus", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPermissionDraft.command", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPermissionDraft.isCritical", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPermissionDraft.requiresDualApproval", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPermissionDraft.riskLevel", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPermissionDraft.isPrivileged", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleDraft.roleType", form, StringComparison.Ordinal);
        Assert.DoesNotContain("PROCESAMIENTO DEL CONTENEDOR", form, StringComparison.Ordinal);
        Assert.DoesNotContain("Procesar contenidos en la", form, StringComparison.Ordinal);
        Assert.Contains("operations: materializationMode === 'LogicalContainer' ? []", form, StringComparison.Ordinal);
        Assert.Contains("technicalRoleOperationTypes.map", form, StringComparison.Ordinal);
        Assert.Contains("4. Acción", form, StringComparison.Ordinal);
        Assert.Contains("technicalAccessResourceTypeOptions.map", form, StringComparison.Ordinal);
        Assert.DoesNotContain("<input value={technicalRoleDraft.resource.resourceType}", form, StringComparison.Ordinal);
        Assert.True(form.IndexOf("3. Conector obligatorio", StringComparison.Ordinal) < form.IndexOf("4. Acción", StringComparison.Ordinal));
        Assert.DoesNotContain("technicalRoleDraft.externalReference", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleDraft.remediationKey", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleDraft.supportsAutomaticProvisioning", form, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleDraft.supportsAutomaticRemoval", form, StringComparison.Ordinal);
        Assert.DoesNotContain("externalReference: technicalRoleDraft.code.trim()", applicationRoleHook, StringComparison.Ordinal);
        Assert.DoesNotContain("remediationKey: technicalRoleDraft.code.trim()", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("/api/technicalaccessmodels/technicalroles", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("materializationMode: draft.materializationMode", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("roleRelations: draft.roleRelations.map", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("operations: physicalRole ? draft.operations : []", applicationRoleHook, StringComparison.Ordinal);
        Assert.DoesNotContain("syncRolePermissions", applicationRoleHook, StringComparison.Ordinal);
        Assert.DoesNotContain("syncRoleChildRoles", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("Sólo contenedor lógico", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("Acceso físico de la plataforma", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("Hereda de", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("Contiene", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("Configuración", applicationRoleDialog, StringComparison.Ordinal);
        Assert.DoesNotContain("Procesamiento del contenedor", applicationRoleDialog, StringComparison.Ordinal);
        Assert.DoesNotContain("Procesar contenidos al", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("technicalRoleDraft.operations.map", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("/api/technicalaccessmodels/technicalroles/preview", applicationRoleHook, StringComparison.Ordinal);
        Assert.Contains("technicalroles/{id}/preview", technicalAccessController, StringComparison.Ordinal);
        Assert.Contains("new TechnicalRoleExecutionResolver().Resolve", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("no admite operaciones propias; sus contenidos se procesan siempre de forma implícita", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("ResolutionFingerprint", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("ReceivingTechnicalRoleId", roleComposition, StringComparison.Ordinal);
        Assert.Contains("ContributingTechnicalRoleId", roleComposition, StringComparison.Ordinal);
        Assert.DoesNotContain("ParentTechnicalRoleId", roleComposition, StringComparison.Ordinal);
        Assert.DoesNotContain("ChildTechnicalRoleId", roleComposition, StringComparison.Ordinal);
        Assert.Contains("/api/technicalaccessmodels/technicalpermissions", applicationHook, StringComparison.Ordinal);
        Assert.Contains("resource: {", applicationHook, StringComparison.Ordinal);
        Assert.Contains("code: draft.resourceCode.trim()", applicationHook, StringComparison.Ordinal);
        Assert.DoesNotContain("api.create<AnyRecord>('technicalaccessresources'", applicationHook, StringComparison.Ordinal);
        Assert.Contains("return externalDuplicate;", technicalAccessService, StringComparison.Ordinal);
        Assert.DoesNotContain("El ID externo indicado ya pertenece al recurso técnico", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("externalReferenceType: specification.externalReference ? specification.externalReferenceType : null", applicationHook, StringComparison.Ordinal);
        Assert.Contains("un único sAMAccountName exacto", applicationHook, StringComparison.Ordinal);
        Assert.Contains("Grupo de Active Directory (sAMAccountName)", applicationPermissionDialog, StringComparison.Ordinal);
        Assert.Contains("technicalAccessResourceTypeOptions.map", applicationPermissionDialog, StringComparison.Ordinal);
        Assert.Contains("technicalAccessResourceTypeOptions.map", applicationRoleDialog, StringComparison.Ordinal);
        Assert.Contains("{ value: 'Function', label: 'Función' }", resourceTypeCatalog, StringComparison.Ordinal);
        Assert.Contains("{ value: 'PlatformRole', label: 'Rol de plataforma' }", resourceTypeCatalog, StringComparison.Ordinal);
        Assert.Contains("defaultTechnicalAccessResourceType", resourceTypeCatalog, StringComparison.Ordinal);
        Assert.DoesNotContain("resource: 'technicalaccessresources', path: 'technicalaccessresources'", adminResourceConfigs, StringComparison.Ordinal);
        Assert.Contains("externalReferenceType = 'SamAccountName'", applicationPermissionModel, StringComparison.Ordinal);
        Assert.Contains("objectPath = ''", applicationPermissionModel, StringComparison.Ordinal);
        Assert.Contains("operations,", applicationHook, StringComparison.Ordinal);
        Assert.Contains("commandTemplate: null, timeoutSeconds: null, maxRetries: null, idempotencyMode: null", applicationHook, StringComparison.Ordinal);
        Assert.Contains("TechnicalAccessDefinitionFields", applicationPermissionDialog, StringComparison.Ordinal);
        Assert.DoesNotContain("Add-ADGroupMember", applicationCommands, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove-ADGroupMember", applicationCommands, StringComparison.Ordinal);
        Assert.DoesNotContain("Get-ADGroupMember", applicationCommands, StringComparison.Ordinal);
        Assert.Contains("/technicalcapabilities", functionalHook, StringComparison.Ordinal);
        Assert.Contains("allowedActions.map", form, StringComparison.Ordinal);
        Assert.DoesNotContain("placeholder=\"Ej.: AdGroupMembership", form, StringComparison.Ordinal);
        Assert.Contains("1. Plataforma Técnica obligatoria", form, StringComparison.Ordinal);
        Assert.Contains("lookupFilters={{ technicalPlatformId: technicalPlatform[0]?.id }}", form, StringComparison.Ordinal);
        Assert.Contains("businessApplicationId: application[0]?.id", form, StringComparison.Ordinal);
        Assert.Contains("lookupFilterKey", enterprisePicker, StringComparison.Ordinal);
        Assert.Contains("Grupo de Active Directory (sAMAccountName)", form, StringComparison.Ordinal);
        Assert.Contains("No ingreses el nombre visible, el SID, el DN ni la ruta lógica AD:GROUPS:", form, StringComparison.Ordinal);
        Assert.Contains("el Conector define dónde buscar", form, StringComparison.Ordinal);
        var targetFields = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "functional-access", "components", "TechnicalAccessTargetFields.tsx"));
        Assert.DoesNotContain("Alcance del recurso", targetFields, StringComparison.Ordinal);
        Assert.DoesNotContain("SID resuelto (sólo lectura)", targetFields, StringComparison.Ordinal);
        Assert.DoesNotContain("DN resuelto (sólo lectura)", targetFields, StringComparison.Ordinal);
        Assert.Contains("resourcePath = null;", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("BuildActiveDirectoryResourceCode", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("El Recurso Técnico de Active Directory debe indicar el sAMAccountName exacto del grupo", technicalAccessService, StringComparison.Ordinal);
        Assert.Contains("<ConnectorCommandEditor", connectorForm, StringComparison.Ordinal);
        Assert.Contains("min-width: 64px", styles, StringComparison.Ordinal);
        Assert.Contains("resolvedExternalReference: ''", model, StringComparison.Ordinal);
        Assert.Contains("@ResourceExternalReference", File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs")), StringComparison.Ordinal);
        Assert.Contains("new ConnectorOperationConfiguration", demoData, StringComparison.Ordinal);
        Assert.Contains("ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector", demoData, StringComparison.Ordinal);
        Assert.DoesNotContain("grantCommandTemplate =", demoData, StringComparison.Ordinal);
        Assert.False(File.Exists(legacyApplicationCommandsPath));
    }



    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisTechnicalPermissionOperationModel;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "build.ps1"))
                && Directory.Exists(Path.Combine(current.FullName, "backend")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("No se encontró la raíz del repositorio SATAxis.");
    }
}
