using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class CertificationCampaignTableSqlTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task ARowWithThousandsOfPendingTasksKeepsEveryTaskAcrossPayloadParts()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var campaign=new CertificationCampaign {Code="MANY-TASKS",Name="Campaña con tareas",Status="Completed"};
        setup.Add(campaign);await setup.SaveChangesAsync();
        setup.AddRange(Enumerable.Range(1,3000).Select(index=>new ExecutionQueueItem
        {
            EntityType=nameof(CertificationCampaign),EntityId=campaign.Id,EntitySequence=index,
            QueueName="prueba-sin-worker",JobType=CertificationCampaignQueueJobTypes.Execute,Status="Queued"
        }));
        await setup.SaveChangesAsync();
        await using var db=fixture.CreateContext();
        var service=new CertificationWorkbenchCampaignQueryService(new EfApplicationDataSession(db),null!,null!);
        var roots=db.CertificationCampaigns.AsNoTracking().Where(item=>!item.IsDeleted);
        var expected=Assert.Single(await service.GetCampaignsAsync(roots,true,CancellationToken.None));
        Assert.Equal(3000,expected.PendingOperations.Count);
        Assert.True(JsonSerializer.Serialize(expected).Length*2L>ReportReadBudget.RowBytes);
        var page=await service.GetCampaignTableAsync(roots,true,new(PageSize:100,ContextIds:[campaign.PublicId]),CancellationToken.None);
        Assert.Equal(1,page.Total);
        Assert.Equal(JsonSerializer.Serialize(expected),JsonSerializer.Serialize(Assert.Single(page.Items)));
        Assert.Equal(JsonSerializer.Serialize(expected),JsonSerializer.Serialize(Assert.Single(page.ContextItems)));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task CampaignPagesKeepGlobalOrderCountsContextAndVisibleStatusWithoutDraftBodies()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var at=new DateTimeOffset(2026,10,1,0,0,0,TimeSpan.Zero);
        var campaigns=Enumerable.Range(0,221).Select(index=>new CertificationCampaign
        {
            Code=$"PAGE-{index:D4}",Name=(index%2==0?"Árbol ":"árbol ")+index.ToString("D4"),
            Status=index%5==0?"Draft":"Completed",CreatedAt=at.AddSeconds(index),
            ScopeJson=JsonSerializer.Serialize(new{executionMode=(index%3) switch{0=>"RunNow",1=>"ScheduleOnce",_=>"Recurring"}})
        }).ToArray();
        setup.AddRange(campaigns);await setup.SaveChangesAsync();
        var running=new CertificationCampaignRun{CertificationCampaignId=campaigns[1].Id,RunNumber="TABLE-RUN",Status="Running"};
        setup.Add(running);
        setup.Add(new ExecutionQueueItem{EntityType=nameof(CertificationCampaign),EntityId=campaigns[2].Id,
            QueueName="prueba-sin-worker",JobType=CertificationCampaignQueueJobTypes.Execute,Status="Queued"});
        await setup.SaveChangesAsync();
        var wideScope=JsonSerializer.Serialize(new{executionMode="ScheduleOnce",unused=new string('x',6_100_000)});
        await setup.CertificationCampaigns.Where(item=>item.Id==campaigns[5].Id).ExecuteUpdateAsync(set=>set
            .SetProperty(item=>item.ScopeJson,wideScope).SetProperty(item=>item.LastExecutionSummaryJson,wideScope));
        await using var db=fixture.CreateContext();
        var service=new CertificationWorkbenchCampaignQueryService(new EfApplicationDataSession(db),null!,null!);
        var roots=db.CertificationCampaigns.AsNoTracking().Where(item=>!item.IsDeleted);
        var all=await service.GetCampaignsAsync(roots,true,CancellationToken.None);
        var comparer=StringComparer.Create(CultureInfo.GetCultureInfo("es"),true);
        var expected=all.OrderBy(row=>row.ExecutionMode switch{"RunNow"=>0,"ScheduleOnce"=>1,_=>2})
            .ThenByDescending(row=>row.Name,comparer).ThenBy(row=>row.Id.ToString("D"),StringComparer.Ordinal).ToArray();
        await db.Database.OpenConnectionAsync();var connection=(SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled=true;connection.ResetStatistics();
        var first=await service.GetCampaignTableAsync(roots,true,new(PageSize:100,SortBy:"name",SortDir:"desc",ContextIds:[expected[^1].Id]),CancellationToken.None);
        Assert.Equal(221,first.Total);Assert.Equal(100,first.Items.Count);
        Assert.Equal(JsonSerializer.Serialize(expected.Take(100)),JsonSerializer.Serialize(first.Items));
        Assert.Equal(expected[^1].Id,Assert.Single(first.ContextItems).Id);
        var last=await service.GetCampaignTableAsync(roots,true,new(Page:99,PageSize:100,SortBy:"name",SortDir:"desc"),CancellationToken.None);
        Assert.Equal(3,last.Page);Assert.Equal(21,last.Items.Count);
        Assert.Equal(expected.Skip(200).Select(row=>row.Id),last.Items.Select(row=>row.Id));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<4_000_000,
            "La tabla no debe descargar borradores ni el alcance completo para obtener su modo de ejecución.");
        var pending=await service.GetCampaignTableAsync(roots,true,new(Status:"PendingExecution"),CancellationToken.None);
        Assert.Equal(campaigns[2].PublicId,Assert.Single(pending.Items).Id);
        var live=await service.GetCampaignTableAsync(roots,true,new(Status:"Running"),CancellationToken.None);
        Assert.Equal(campaigns[1].PublicId,Assert.Single(live.Items).Id);
        var launching=await service.GetCampaignTableAsync(roots,true,new(Status:"PendingExecution",LaunchingIds:[campaigns[3].PublicId]),CancellationToken.None);
        Assert.Equal(2,launching.Total);Assert.Contains(launching.Items,item=>item.Id==campaigns[3].PublicId);
        var searched=await service.GetCampaignTableAsync(roots,true,new(Search:"PAGE-000",SortBy:"code"),CancellationToken.None);
        Assert.Equal(10,searched.Total);
        var scoped=await service.GetCampaignTableAsync(roots.Where(item=>item.Id!=campaigns[2].Id),true,
            new(Status:"PendingExecution",ContextIds:[campaigns[2].PublicId]),CancellationToken.None);
        Assert.Equal(0,scoped.Total);Assert.Empty(scoped.ContextItems);
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.GetCampaignTableAsync(roots,true,new(),cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
