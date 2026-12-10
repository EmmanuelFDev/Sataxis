using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    public static IEnumerable<object[]> FollowUpOwnerTypes()
        => ("Person Account AccountTechnicalConnection ApplicationConnectorAccountRecipient BusinessApplication BusinessApplicationConnector "
            + "TechnicalPlatform TechnicalConnection Connector TechnicalRole TechnicalPermission TechnicalAccessResource "
            + "AgileTribe AgileSquad AgileChapter AgileGuild AgileRole AgileStructureRoleConfiguration PersonAgileRoleAssignment "
            + "OrganizationUnit OrganizationUnitType OrganizationUnitPosition OrganizationUnitPositionLaborRole Position PositionLaborRole "
            + "LaborRole CostCenter BusinessProcess PersonOrganizationalAssignment PersonAdditionalLaborRoleAssignment "
            + "ActionGovernancePolicy AccessGovernancePolicy AccessPolicyException AccessDeviation SoDRule "
            + "CertificationCampaign CertificationCampaignRun ReportDefinition ReportRun ScheduledJob "
            + "SysUser SysGroup SysRole Company MatrixGroup MatrixTemplate SecurityMatrix").Split(' ').Select(type => new object[] { type });

    [Theory, MemberData(nameof(FollowUpOwnerTypes))]
    public async Task ClosedFollowUpNeverReturnsInEntityOrTaskPendingProjections(string entityType)
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = entityType,
            EntityId = 100, EntitySequence = 1, Status = ExecutionQueueStatuses.Failed, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(root); await db.SaveChangesAsync();
        var before = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single();
        root.ResultJson = AdministrativeClosureMetadata.Record(root.ResultJson, new(1, root.PublicId, Guid.NewGuid(),
            DateTimeOffset.UtcNow, "Seguimiento revisado", before.AdministrativeClosureScopeVersion, 1));
        await db.SaveChangesAsync();
        var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, entityType,
            new Dictionary<long, Guid> { [100] = Guid.NewGuid() });
        Assert.Empty(own);
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
        var history = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single();
        Assert.NotNull(history.Summary.AdministrativeClosure);
        Assert.Equal(ExecutionQueueStatuses.Failed, history.Task.Status);
    }

    [Theory]
    [InlineData(nameof(ScheduledJob), ExecutionQueueTypes.ScheduledJob)]
    [InlineData(nameof(ReportRun), ExecutionQueueTypes.ReportGeneration)]
    [InlineData(nameof(Connector), ExecutionQueueTypes.ConnectorRead)]
    public async Task ClosedNativeJobDoesNotReappearThroughTheOperationalFailureFallback(string entityType, string jobType)
    {
        await using var db = CreateDatabase();
        if (entityType == nameof(Connector))
        {
            db.AddRange(new TechnicalPlatform { Id = 100, Code = "SEGUIMIENTO", Name = "Plataforma" },
                new TechnicalConnection { Id = 100, TechnicalPlatformId = 100, Code = "SEGUIMIENTO", Name = "Conexión", Type = TechnicalConnectionTypes.SqlServer },
                new Connector { Id = 100, TechnicalConnectionId = 100, Code = "SEGUIMIENTO", Name = "Conector" });
            await db.SaveChangesAsync();
        }
        var root = new ExecutionQueueItem { JobType = jobType, EntityType = entityType, EntityId = 100,
            Status = ExecutionQueueStatuses.Failed, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(root); await db.SaveChangesAsync();
        var before = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id], false, default)).Single();
        root.ResultJson = AdministrativeClosureMetadata.Record(root.ResultJson, new(1, root.PublicId, Guid.NewGuid(),
            DateTimeOffset.UtcNow, "Seguimiento revisado", before.AdministrativeClosureScopeVersion, 1));
        await db.SaveChangesAsync();
        Assert.Empty(await RelatedOperationSummaryQuery.LoadAsync(db, entityType,
            [new(100, entityType, 100, Guid.NewGuid(), "Trabajo", "Trabajo revisado")], default,
            includeOperationalJobs: true, includeFailedOperationalJobs: true));
    }
}
