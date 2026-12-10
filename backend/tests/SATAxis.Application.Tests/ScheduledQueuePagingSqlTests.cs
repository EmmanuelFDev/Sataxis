using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ScheduledQueuePagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task UnifiedQueuePagesBothSourcesInSqlAndLoadsFullResultOnlyForTheSelectedItem()
    {
        await using var fixture=new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var now=DateTimeOffset.UtcNow;
        var parameters=JsonSerializer.Serialize(new {marker="__NO_LISTAR_CONFIGURACION__"+new string('P',262144)});
        var jobs=Enumerable.Range(0,137).Select(i=>new ScheduledJob
        {
            Code=$"QUEUE-{i:D3}",Name=$"Proceso {i:D3}",JobType="ConnectorRead",ScheduleType="Manual",IsEnabled=i%5!=0,
            Status=i%7==0?"Running":i%3==0?"Completed":"Idle",NextRunAt=i%2==0?now.AddMinutes(i):null,
            ParametersJson=parameters,LastResultMessage=new string('L',5000)+i.ToString("D3")
        }).ToArray();
        var campaign=new CertificationCampaign {Code="QUEUE-CERT",Name="Campaña de la cola",IsDeleted=true};
        db.AddRange(jobs); db.Add(campaign); await db.SaveChangesAsync();
        var run=new CertificationCampaignRun {CertificationCampaignId=campaign.Id,RunNumber="QUEUE-RUN"};
        db.Add(run); await db.SaveChangesAsync();
        db.AddRange(Enumerable.Range(0,75).Select(i=>new ExecutionQueueItem
        {
            QueueName="certification",JobType=ExecutionQueueTypes.CertificationCampaign,Status="Queued",AvailableAt=now.AddMinutes(-1),
            EntityType=i%2==0?nameof(CertificationCampaign):nameof(CertificationCampaignRun),EntityId=i%2==0?campaign.Id:run.Id,
            PayloadJson=parameters,ProgressMessage="En cola"
        }));
        db.Add(new ExecutionQueueItem {EntityType=nameof(ScheduledJob),EntityId=jobs[^1].Id,
            JobType=ExecutionQueueTypes.OperationalCatalogLifecycle,OperationType=ExecutionOperationTypes.Delete,Status="Queued"});
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service=new ScheduledJobService(db,new ExecutionQueueService(db));
        var first=await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(PageSize:100));
        Assert.Equal(212,first.Total); Assert.Equal(100,first.Items.Count);
        Assert.Empty(first.Running);
        var all=first.Items.ToList();
        for(var page=2;page<=3;page++) all.AddRange((await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(Page:page,PageSize:100))).Items);
        Assert.Equal(212,all.Count); Assert.Equal(212,all.Select(row=>(row.Source,row.Id)).Distinct().Count());
        Assert.Equal(75,all.Count(row=>row.Name==campaign.Name));
        Assert.DoesNotContain("__NO_LISTAR_CONFIGURACION__",JsonSerializer.Serialize(all));
        Assert.All(all.Where(row=>row.Source=="ScheduledJob"),row=>Assert.Equal(2000,row.LastResultMessage.Length));
        var last=await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(Page:99999,PageSize:100));
        Assert.Equal(3,last.Page); Assert.Equal(12,last.Items.Count);
        var selected=Assert.Single((await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(
            PageSize:1,Search:"No coincide",Filter:"disabled",ItemId:jobs[^1].PublicId))).Items);
        Assert.Equal(5003,selected.LastResultMessage.Length); Assert.True(selected.DeletionPending);
        Assert.False(selected.CanPause); Assert.False(selected.CanRunNow);
        foreach(var direction in new[]{"asc","desc"})
        {
            var status=await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(PageSize:200,SortBy:"status",SortDir:direction));
            Assert.Equal(212,status.Total); Assert.Equal(200,status.Items.Count);
            Assert.Contains(status.Items,row=>row.Id==jobs[^1].PublicId && row.DeletionPending);
        }
        var searching=await service.GetQueueOverviewAsync(false,new ScheduledQueueQueryRequest(PageSize:100,Search:"Proceso 13"));
        Assert.Equal(7,searching.Total); Assert.Equal(7,searching.Items.Count);
        var paused=await service.GetQueueOverviewAsync(true,new ScheduledQueueQueryRequest(PageSize:100,Filter:"paused"));
        Assert.Equal(212,paused.Total); Assert.All(paused.Items,row=>Assert.Equal("Cola pausada",row.QueueState));
    }
}
