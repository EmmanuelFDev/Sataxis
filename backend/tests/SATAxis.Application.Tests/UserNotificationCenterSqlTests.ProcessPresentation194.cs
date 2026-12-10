using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerTheory, Trait("Category","LiveConnector")]
    [InlineData("Activate",true,"")] [InlineData("Deactivate",true,"")] [InlineData("Activate",false,"")]
    [InlineData("Activate",true,"Root")] [InlineData("Activate",true,"Child")]
    public async Task ProcessPresentation194KeepsOneFinalAndHistoricalEvidenceAndOnlyResolvesProvenObsoleteWork(string operation,bool obsolete,string warningSource)
    {
        await using var fixture=new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db=fixture.CreateContext(); var user=(await UsersAsync(db))[0];
        var person=new Person { EmployeeNumber="PROCESO194",FirstName="Ana",LastName="Martínez" };
        var other=new Person { EmployeeNumber="AJENO-PROCESO194" };
        db.AddRange(person,other);await db.SaveChangesAsync();
        var graph=await AssignedCatalogEvent194Sql.SeedAccessAsync(db,person,other);
        var account=await db.Accounts.SingleAsync(x=>x.PersonId==person.Id);
        var grant=operation=="Deactivate";
        var old=new AccessRemediationTask { TaskNumber="ANTERIOR194",PersonId=person.Id,AccountId=account.Id,
            TechnicalPlatformId=account.TechnicalPlatformId,TechnicalPermissionId=graph.Shared.Id,
            RemediationType=grant ? "GovernedPermissionGrant" : "GovernedPermissionRevoke",Status="Cancelled",IsDryRunOnly=false };
        db.Add(old);await db.SaveChangesAsync();
        var scope=new PolicyAccessReconciliationScope([],[],[graph.Shared.Id],AccountIds:[account.Id],
            GrantTechnicalPermissionIds:!grant && obsolete ? [graph.Shared.Id] : [],
            RemovedTechnicalPermissionIds:grant && obsolete ? [graph.Shared.Id] : []);
        var root=new ExecutionQueueItem { EntityType=nameof(Person),EntityId=person.Id,OperationType=operation,
            JobType=ExecutionQueueTypes.AccessModelReconciliation,Status="Completed",FinishedAt=DateTimeOffset.UtcNow,
            ResultJson=new PolicyAccessReconciliationCheckpoint(nameof(Person),person.Id,
                new Dictionary<long,PolicyAccessReconciliationScope> { [person.Id]=scope }).Write(warningSource=="Root" ? "{\"warningCount\":1}" : "{}") };
        db.Add(root);await db.SaveChangesAsync();
        var child=new ExecutionQueueItem { EntityType=nameof(Person),EntityId=person.Id,
            JobType=ExecutionQueueTypes.AccessModelPersonReconciliation,Status="Completed",FinishedAt=DateTimeOffset.UtcNow,
            ParentExecutionQueueItemId=root.Id,ResultJson=warningSource=="Child" ? "{\"warningCount\":1}" : "{}" };
        var previous=new ExecutionQueueItem { EntityType=nameof(AccessRemediationTask),EntityId=old.Id,
            JobType=ExecutionQueueTypes.AccessRemediationExecution,Status="Cancelled",Attempts=1,FinishedAt=DateTimeOffset.UtcNow,
            CancelRequestedAt=DateTimeOffset.UtcNow,ResultJson="{\"externalMutationStarted\":false}" };
        db.AddRange(child,previous);await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId=old.Id,ExecutionQueueItemId=child.Id });await db.SaveChangesAsync();
        var outcome=await OrganizationalNoticeService.ReadBusinessScopeAsync(db,root,[person.Id],default);
        Assert.False(outcome.Pending);Assert.Equal(obsolete ? "Completed" : "Cancelled",outcome.Outcome);
        Assert.Equal(warningSource.Length>0,outcome.Warnings);
        Assert.Equal(obsolete ? 1 : 0,outcome.Resolutions.Count);
        var at=DateTimeOffset.UtcNow;
        var title=$"Identidad «Ana Martínez» {(grant ? "desactivada" : "activada")}: revisión de accesos finalizada con cancelaciones";
        var fact=new NotificationOccurrence { SourceType="Catalog",SourceId=root.PublicId,ExecutionId=root.PublicId,
            ResourceType=nameof(Person),ResourceId=person.PublicId,Reference=person.FullName,Kind="ProcessResult",
            EventKey=$"catalog:{root.PublicId:D}:result:Cancelled:1",Title=title,Summary="Texto técnico anterior. "+NotificationProcessText.RemovedExplanation,
            Severity="Warning",OccurredAt=at,PermissionModule="access-change-tasks",
            ContextJson=NotificationResultMetricsStorage.Capture(null,[new("Trabajos derivados",1,1,0,null,0,0),new("Cuentas del alcance",1),new("Tareas de acceso",1,0,0,0,0,1,0)]) };
        await new NotificationPublisher(db).PublishAsync(fact,[user.Id],"Solicitante del cambio",default);await db.SaveChangesAsync();
        var copy=await db.UserNotifications.SingleAsync();copy.IsArchived=true;copy.IsRead=true;await db.SaveChangesAsync();
        var factVersion=fact.RowVersion.ToArray();var copyVersion=copy.RowVersion.ToArray();var json=fact.ContextJson;
        var factsBefore=await db.NotificationOccurrences.CountAsync();var copiesBefore=await db.UserNotifications.CountAsync();
        db.ChangeTracker.Clear();
        var causal=await OrganizationalNoticeService.ReadScopeTasksAsync(db,[root.Id],default);
        var recordedTasks=await db.AccessRemediationTasks.AsNoTracking().Where(x=>x.Id==old.Id).ToArrayAsync();
        var recordedResolutions=await ObsoleteAccessCancellationQuery.ReadAsync(db,causal.Ids,recordedTasks,default,at);
        Assert.Equal(obsolete ? 1 : 0,recordedResolutions.Count);
        Assert.Equal(1,Assert.Single(causal.Metrics).Total);
        var center=Center(db,user);
        var listed=Assert.Single((await center.ListAsync(new() { Archived=true },false,default)).Items);
        Assert.Equal(person.PublicId,listed.Event!.PrimaryResource!.Id);
        Assert.Equal("person",listed.Event.PrimaryResource.Kind);
        var detail=(await center.DetailAsync(copy.PublicId,default))!;
        var resolved=obsolete && warningSource.Length==0;
        Assert.Equal(resolved ? "Completed" : "Cancelled",detail.Notification.State!.Code);
        Assert.Equal(resolved ? "Finalizada" : "Con cancelaciones",detail.Notification.State.Label);
        Assert.Equal(resolved ? title.Replace(" con cancelaciones","") : title,detail.Notification.Title);
        Assert.Equal(resolved ? 1 : 0,detail.ResultResolutions.Count);
        Assert.DoesNotContain(NotificationProcessText.RemovedExplanation,detail.Notification.Summary);
        Assert.DoesNotContain("Trabajos derivados",detail.Notification.Summary);
        Assert.Equal(1,detail.ResultMetrics.Single(x=>x.Label=="Tareas de acceso").Cancelled);
        Assert.True(detail.Notification.IsRead);Assert.True(detail.Notification.IsArchived);
        var persisted=await db.NotificationOccurrences.SingleAsync(x=>x.Id==fact.Id);
        Assert.Equal(title,persisted.Title);Assert.Equal(json,persisted.ContextJson);Assert.Equal(factVersion,persisted.RowVersion);
        Assert.Equal(copyVersion,(await db.UserNotifications.SingleAsync()).RowVersion);
        Assert.Equal(factsBefore,await db.NotificationOccurrences.CountAsync());Assert.Equal(copiesBefore,await db.UserNotifications.CountAsync());
    }
}
