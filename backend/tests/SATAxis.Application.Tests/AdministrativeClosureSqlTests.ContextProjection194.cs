using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AdministrativeClosureSqlTests
{
    public static IEnumerable<object[]> ClosedAccessContexts194()
    {
        foreach (var owner in new[] { nameof(Person), nameof(Account), nameof(BusinessApplication), nameof(TechnicalPlatform),
                     nameof(TechnicalConnection), nameof(Connector), nameof(TechnicalRole), nameof(TechnicalPermission), nameof(AccessRemediationTask) })
        {
            foreach (var continuation in new[] { "Closed", "NewAttempt", "NewQueue", "NewApproval" }) yield return [owner,continuation];
            if(owner is nameof(Person) or nameof(Account)) yield return [owner,"OtherTask"];
        }
    }

    [LiveSqlServerTheory, MemberData(nameof(ClosedAccessContexts194)), Trait("Category", "LiveConnector")]
    public async Task ClosedAccessEvent194DoesNotReturnAsAnIndependentPendingTaskAndNewWorkReappears(string owner, string continuation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var focus = new Person { EmployeeNumber = "CIERRE-PROYECCION194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "FUERA-PROYECCION194", FirstName = "Persona", LastName = "Ajena" };
        db.AddRange(focus,other); await db.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(db,focus,other);
        var connector = await db.Connectors.SingleAsync(); var connection = await db.TechnicalConnections.SingleAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync(); var account = await db.Accounts.SingleAsync(x=>x.PersonId==focus.Id);
        var identity = await db.AccountTechnicalConnections.SingleAsync(x=>x.AccountId==account.Id);
        var app = await db.BusinessApplications.SingleAsync();
        var technicalRole = new TechnicalRole { Code="CIERRE-ROL194",Name="Rol del contexto",BusinessApplicationId=app.Id,
            ConnectorId=connector.Id,TechnicalAccessResourceId=graph.Shared.TechnicalAccessResourceId,
            MaterializationMode=TechnicalRoleMaterializationModes.PlatformEntitlement,DefaultTargetScope=TechnicalRoleOperationTargetScopes.RoleOnly };
        var admin = new SysUser { Username="admin-proyeccion194" }; var role = new SysRole { Code=SysRoleCodes.IamAdministrator };
        db.AddRange(technicalRole,admin,role); await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId=admin.Id,SysRoleId=role.Id });
        var task = new AccessRemediationTask { TaskNumber="CIERRE-CONTEXTO194",PersonId=focus.Id,AccountId=account.Id,
            TechnicalPlatformId=platform.Id,BusinessApplicationId=app.Id,ConnectorId=connector.Id,AccountTechnicalConnectionId=identity.Id,
            TechnicalRoleId=owner==nameof(TechnicalRole) ? technicalRole.Id : null,
            TechnicalPermissionId=owner==nameof(TechnicalRole) ? null : graph.Shared.Id,
            Status=AccessRemediationStatuses.Failed,RemediationType=owner==nameof(TechnicalRole) ? "GovernedRoleRevoke" : "GovernedPermissionRevoke",RecommendedAction="Revocar acceso" };
        var root = new ExecutionQueueItem { EntityType=nameof(Person),EntityId=focus.Id,EntitySequence=1,JobType=ExecutionQueueTypes.AccessModelReconciliation,
            Status=ExecutionQueueStatuses.Running,Attempts=1,StartedAt=DateTimeOffset.UtcNow };
        db.AddRange(root,task); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem { JobType=ExecutionQueueTypes.AccessRemediationExecution,EntityType=nameof(AccessRemediationTask),EntityId=task.Id,
            ParentExecutionQueueItemId=root.Id,Status=ExecutionQueueStatuses.Failed,Attempts=1,FinishedAt=DateTimeOffset.UtcNow,
            ResultJson=JsonSerializer.Serialize(new { externalMutationStarted=false,retryEvidence=new AccessRetryEvidence(1,false,false,false,null) }) };
        db.Add(failed); await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId=task.Id,ExecutionQueueItemId=root.Id });
        var resource = new ExecutionQueueItemResource { ExecutionQueueItemId=failed.Id,
            ResourceKey=(owner==nameof(Account) ? "account:"+account.Id : "accounttechnicalconnection:"+identity.Id) };
        db.Add(resource);root.Status=ExecutionQueueStatuses.Completed;root.FinishedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        var taskVersion=task.RowVersion.ToArray();var resourceVersion=resource.RowVersion.ToArray();
        var queue = new ExecutionQueueService(db,new Actor(admin.PublicId),PartialUpdateSqlFixture.Audit(db));
        var before=(await queue.GetAsync(root.PublicId))!;
        await queue.RecoverOperabilityAsync(root.PublicId,new(before.RowVersion,"Cerrar el seguimiento sin modificar el acceso",true)
            { CloseFollowUp=true,ScopeVersion=before.AdministrativeClosureScopeVersion });
        var ownerId = owner switch { nameof(Person)=>focus.Id,nameof(Account)=>account.Id,nameof(BusinessApplication)=>app.Id,
            nameof(TechnicalPlatform)=>platform.Id,nameof(TechnicalConnection)=>connection.Id,nameof(Connector)=>connector.Id,
            nameof(TechnicalRole)=>technicalRole.Id,nameof(TechnicalPermission)=>graph.Shared.Id,_=>task.Id };
        var owners=new Dictionary<long,IReadOnlyList<GovernedOperationSummaryDto>> { [ownerId]=[] };
        db.ChangeTracker.Clear();
        Assert.Empty(await IndependentAccessOperationSummaryQuery.LoadAsync(db,owner,owners,default));
        if(owner==nameof(Person)) Assert.Empty((await new PersonPublicBoundaryService(db).ToResponseAsync(await db.Persons.SingleAsync(x=>x.Id==focus.Id))).PendingOperations);
        if(owner==nameof(Account))
        {
            var response=await new PersonWorkspaceQueryService(db,null!).GetAccountsAsync(focus.PublicId);
            Assert.Equal(UseCaseHttpStatus.Ok,response.Status);
            var rows=JsonSerializer.SerializeToElement(response.Value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(0,Assert.Single(rows.EnumerateArray(),x=>x.GetProperty("id").GetGuid()==account.PublicId).GetProperty("pendingOperations").GetArrayLength());
        }
        if(continuation=="NewAttempt") await db.ExecutionQueueItems.Where(x=>x.Id==failed.Id).ExecuteUpdateAsync(x=>x.SetProperty(q=>q.Attempts,2));
        if(continuation=="NewQueue") {db.Add(new ExecutionQueueItem { JobType=ExecutionQueueTypes.AccessRemediationExecution,EntityType=nameof(AccessRemediationTask),EntityId=task.Id,
            ParentExecutionQueueItemId=root.Id,Status=ExecutionQueueStatuses.Queued });await db.SaveChangesAsync();}
        if(continuation=="NewApproval") await db.AccessRemediationTasks.Where(x=>x.Id==task.Id).ExecuteUpdateAsync(x=>x.SetProperty(t=>t.Status,AccessRemediationStatuses.PendingApproval));
        var expectedTask=task.PublicId;
        if(continuation=="OtherTask")
        {
            var fresh=new AccessRemediationTask { TaskNumber="OTRO-CONTEXTO194",PersonId=focus.Id,AccountId=account.Id,
                TechnicalPlatformId=platform.Id,BusinessApplicationId=app.Id,ConnectorId=connector.Id,AccountTechnicalConnectionId=identity.Id,
                TechnicalPermissionId=graph.Shared.Id,Status=AccessRemediationStatuses.Failed,RemediationType="GovernedPermissionRevoke" };
            db.Add(fresh);await db.SaveChangesAsync();expectedTask=fresh.PublicId;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId=fresh.Id,ExecutionQueueItemId=root.Id });await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        var pending=await IndependentAccessOperationSummaryQuery.LoadAsync(db,owner,owners,default);
        if(continuation=="Closed") Assert.Empty(pending);
        else Assert.Equal(expectedTask,Assert.Single(pending[ownerId]).TaskId);
        var preserved=await db.AccessRemediationTasks.SingleAsync(x=>x.Id==task.Id);
        if(continuation!="NewApproval") {Assert.Equal(AccessRemediationStatuses.Failed,preserved.Status);Assert.Equal(taskVersion,preserved.RowVersion);}
        var reservation=await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x=>x.Id==resource.Id);
        Assert.False(reservation.IsDeleted);Assert.Equal(resourceVersion,reservation.RowVersion);
    }
}
