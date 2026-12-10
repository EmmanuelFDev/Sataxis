using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class AccessRemediationLifecycleContractTests
{
    [Fact]
    public void RemediationEntitiesHaveHistoricalNoActionForeignKeysAndUnfilteredIndexes()
    {
        using var db = CreateDbContext();
        var task = AssertEntity<AccessRemediationTask>(db);
        var evidence = AssertEntity<AccessRemediationEvidence>(db);
        var run = AssertEntity<AutomatedRemediationRun>(db);
        var approval = AssertEntity<AccessRemediationApproval>(db);

        AssertOptionalForeignKey<AccessDeviation>(task, nameof(AccessRemediationTask.AccessDeviationId));
        AssertOptionalForeignKey<CertificationCampaign>(task, nameof(AccessRemediationTask.CertificationCampaignId));
        AssertOptionalForeignKey<CertificationItem>(task, nameof(AccessRemediationTask.CertificationItemId));
        AssertOptionalForeignKey<TechnicalPlatform>(task, nameof(AccessRemediationTask.TechnicalPlatformId));
        AssertOptionalForeignKey<BusinessApplication>(task, nameof(AccessRemediationTask.BusinessApplicationId));
        AssertOptionalForeignKey<Person>(task, nameof(AccessRemediationTask.PersonId));
        AssertOptionalForeignKey<Account>(task, nameof(AccessRemediationTask.AccountId));
        AssertOptionalForeignKey<ApplicationConnectorAccountRecipient>(task, nameof(AccessRemediationTask.ApplicationConnectorAccountRecipientId));
        AssertOptionalForeignKey<Connector>(task, nameof(AccessRemediationTask.ConnectorId));
        AssertOptionalForeignKey<AccountTechnicalConnection>(task, nameof(AccessRemediationTask.AccountTechnicalConnectionId));
        AssertOptionalForeignKey<TechnicalRole>(task, nameof(AccessRemediationTask.TechnicalRoleId));
        AssertOptionalForeignKey<TechnicalPermission>(task, nameof(AccessRemediationTask.TechnicalPermissionId));
        AssertOptionalForeignKey<SysUser>(task, nameof(AccessRemediationTask.ResponsibleSysUserId));
        AssertOptionalForeignKey<SysUser>(task, nameof(AccessRemediationTask.VerifierSysUserId));

        AssertRequiredForeignKey<AccessRemediationTask>(evidence, nameof(AccessRemediationEvidence.AccessRemediationTaskId));
        AssertRequiredForeignKey<AccessRemediationTask>(run, nameof(AutomatedRemediationRun.AccessRemediationTaskId));
        AssertOptionalForeignKey<Connector>(run, nameof(AutomatedRemediationRun.ConnectorId));
        AssertRequiredForeignKey<AccessRemediationTask>(approval, nameof(AccessRemediationApproval.AccessRemediationTaskId));
        AssertRequiredForeignKey<SysUser>(approval, nameof(AccessRemediationApproval.ApproverSysUserId));

        var taskForeignKeyProperties = new[]
        {
            nameof(AccessRemediationTask.AccessDeviationId),
            nameof(AccessRemediationTask.CertificationCampaignId),
            nameof(AccessRemediationTask.CertificationItemId),
            nameof(AccessRemediationTask.TechnicalPlatformId),
            nameof(AccessRemediationTask.BusinessApplicationId),
            nameof(AccessRemediationTask.PersonId),
            nameof(AccessRemediationTask.AccountId),
            nameof(AccessRemediationTask.ApplicationConnectorAccountRecipientId),
            nameof(AccessRemediationTask.ConnectorId),
            nameof(AccessRemediationTask.AccountTechnicalConnectionId),
            nameof(AccessRemediationTask.TechnicalRoleId),
            nameof(AccessRemediationTask.TechnicalPermissionId),
            nameof(AccessRemediationTask.ResponsibleSysUserId),
            nameof(AccessRemediationTask.VerifierSysUserId)
        };
        foreach (var propertyName in taskForeignKeyProperties)
            AssertUnfilteredIndex(task, propertyName);

        AssertUnfilteredIndex(evidence, nameof(AccessRemediationEvidence.AccessRemediationTaskId));
        AssertUnfilteredIndex(run, nameof(AutomatedRemediationRun.AccessRemediationTaskId));
        AssertUnfilteredIndex(run, nameof(AutomatedRemediationRun.ConnectorId));
        AssertUnfilteredIndex(approval, nameof(AccessRemediationApproval.AccessRemediationTaskId));
        AssertUnfilteredIndex(approval, nameof(AccessRemediationApproval.ApproverSysUserId));

        var activeApprovalIndex = Assert.Single(approval.GetIndexes(), candidate =>
            candidate.IsUnique
            && candidate.Properties.Select(x => x.Name).SequenceEqual(new[]
            {
                nameof(AccessRemediationApproval.AccessRemediationTaskId),
                nameof(AccessRemediationApproval.ApproverSysUserId)
            }));
        Assert.Equal("[IsDeleted] = 0 AND [ObligationId] IS NULL", activeApprovalIndex.GetFilter());
        var contextualApprovalIndex = Assert.Single(approval.GetIndexes(), candidate =>
            candidate.IsUnique
            && candidate.Properties.Select(x => x.Name).SequenceEqual(new[]
            {
                nameof(AccessRemediationApproval.AccessRemediationTaskId),
                nameof(AccessRemediationApproval.ObligationId)
            }));
        Assert.Equal("[IsDeleted] = 0 AND [ObligationId] IS NOT NULL", contextualApprovalIndex.GetFilter());
    }

    [Fact]
    public void RejectionAndReopenPreserveInvalidatedApprovalsAsHistory()
    {
        var root = FindRepositoryRoot();
        var service = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);

        Assert.DoesNotContain("_db.AccessRemediationApprovals.RemoveRange(approvals);", service, StringComparison.Ordinal);
        Assert.Contains("approval.IsDeleted = true;", service, StringComparison.Ordinal);
        Assert.Contains("approval.UpdatedAt = invalidatedAt;", service, StringComparison.Ordinal);
    }

    private static IEntityType AssertEntity<TEntity>(SataxisDbContext db)
    {
        var entity = db.Model.FindEntityType(typeof(TEntity));
        Assert.NotNull(entity);
        return entity!;
    }

    private static void AssertOptionalForeignKey<TPrincipal>(
        IEntityType entity,
        string propertyName
    )
    {
        AssertForeignKey<TPrincipal>(entity, propertyName, required: false);
    }

    private static void AssertRequiredForeignKey<TPrincipal>(
        IEntityType entity,
        string propertyName
    )
    {
        AssertForeignKey<TPrincipal>(entity, propertyName, required: true);
    }

    private static void AssertForeignKey<TPrincipal>(
        IEntityType entity,
        string propertyName,
        bool required
    )
    {
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.Equal(required, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
    }

    private static void AssertUnfilteredIndex(
        IEntityType entity,
        string propertyName
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
