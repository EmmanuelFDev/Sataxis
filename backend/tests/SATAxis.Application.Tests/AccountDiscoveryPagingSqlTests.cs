using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class AccountDiscoveryPagingSqlTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task PdfKeepsItsRetentionBudgetBetweenDiscoveryObservationPages()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var platform=new TechnicalPlatform{Code="PDF-DISC-PL",Name="Plataforma"};
        var campaign=new CertificationCampaign{Code="PDF-DISC-CAMP",Name="Campaña"};
        db.AddRange(platform,campaign);await db.SaveChangesAsync();
        var connection=new TechnicalConnection{Code="PDF-DISC-CON",Name="Conexión",TechnicalPlatformId=platform.Id};
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="PDF-DISC-RUN",
            Status="Completed",StartedAt=DateTimeOffset.UtcNow.AddMinutes(-1),FinishedAt=DateTimeOffset.UtcNow};
        db.AddRange(connection,run);await db.SaveChangesAsync();
        var connector=new Connector{Code="PDF-DISC",Name="Conector",TechnicalConnectionId=connection.Id};
        db.Add(connector);await db.SaveChangesAsync();
        var execution=new AccountDiscoveryExecution{CertificationCampaignRunId=run.Id,ConnectorId=connector.Id,
            PolicySnapshotJson=JsonSerializer.Serialize(new AccountPolicyView(connector.PublicId,"Disabled","Disabled",null,"r",[],"")),
            PersonCoverageJson="[]",PersonInputsJson="[]",Status="KnownAccountsOnly"};
        db.Add(execution);await db.SaveChangesAsync();
        var message=new string('x',50_000);
        db.AddRange(Enumerable.Range(0,201).Select(index=>new AccountDiscoveryObservation{
            AccountDiscoveryExecutionId=execution.Id,ExternalAccountId="PDF-CUENTA-"+index,
            AccountName="Cuenta",Status="Uncatalogued",Message=message,CandidatePersonIdsJson="[]"}));
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var discovery=new AccountDiscoveryService(db,null!,null!,null!,null!,null!);
        Assert.Equal(100,(await discovery.ReadObservationsAsync(execution.PublicId,1,100)).Items.Count);
        Assert.Equal(100,(await discovery.ReadObservationsAsync(execution.PublicId,2,100)).Items.Count);
        var service=new SATAxis.Infrastructure.Services.CertificationCampaignApplicationService(db,null!,null!,null!,null!,
            PartialUpdateSqlFixture.CurrentUser(),accountDiscovery:discovery);
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetPdfDataAsync(run.PublicId));
        Assert.Contains("capacidad de lectura",error.Message);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task MetadataCoverageAndObservationInputsAreSelectedBeforeReadingHistoricalBodies()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var platform=new TechnicalPlatform{Code="DISC-PL",Name="Plataforma"};
        var campaign=new CertificationCampaign{Code="DISC-CAMP",Name="Campaña"};
        setup.AddRange(platform,campaign);await setup.SaveChangesAsync();
        var connection=new TechnicalConnection{Code="DISC-CONNECTION",Name="Conexión",TechnicalPlatformId=platform.Id};
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="DISC-RUN"};
        var person=new Person{FirstName="Nombre",LastName="Actual"};
        setup.AddRange(connection,run,person);await setup.SaveChangesAsync();
        var connectors=Enumerable.Range(1,221).Select(index=>new Connector{Code=$"DISC-{index:D4}",Name="Ámbito "+index,
            TechnicalConnectionId=connection.Id}).ToArray();
        setup.AddRange(connectors);await setup.SaveChangesAsync();
        var at=new DateTimeOffset(2026,10,1,0,0,0,TimeSpan.Zero);
        var diagnostic=new ExternalOperationErrorDiagnostic(Guid.NewGuid(),at,"historia",new("SQL","Lectura"),[],"Traza histórica");
        var coverage=Enumerable.Range(0,10000).Select(index=>new AccountDiscoveryCoverage(index==0?person.PublicId:Guid.NewGuid(),
            connectors[0].PublicId,[],"Complete","Comparación completa","Disabled",0,index%3,"Identidad histórica "+index)
            {Diagnostic=index==3?diagnostic:null}).ToArray();
        var executions=connectors.Select((connector,index)=>new AccountDiscoveryExecution
        {
            CertificationCampaignRunId=run.Id,ConnectorId=connector.Id,
            PolicySnapshotJson=JsonSerializer.Serialize(new AccountPolicyView(connector.PublicId,"Disabled","Disabled",null,"revision",[],"Inferencia desactivada")),
            PersonCoverageJson=JsonSerializer.Serialize(index==0?coverage:coverage.Take(1).Select(item=>item with{ConnectorId=connector.PublicId})),
            Status=index%5==0?"KnownAccountsOnly":"Complete",StartedAt=at.AddSeconds(index),FinishedAt=at.AddMinutes(1),
            ExternalScope="Ámbito congelado",ExternalAccountIdType="ExternalId"
        }).ToArray();
        setup.AddRange(executions);await setup.SaveChangesAsync();
        var frozen=JsonSerializer.Serialize(new object[]{new AccountDiscoveryPersonInput(person.PublicId,null,"revision-histórica"),
            new{PersonId=Guid.NewGuid(),Revision="otra",Unused=new string('x',6_100_000)}});
        await setup.AccountDiscoveryExecutions.Where(row=>row.Id==executions[0].Id).ExecuteUpdateAsync(set=>set.SetProperty(row=>row.PersonInputsJson,frozen));
        setup.Add(new AccountDiscoveryObservation{AccountDiscoveryExecutionId=executions[0].Id,ExternalAccountId="CUENTA-1",
            AccountName="cuenta",Status="Unique",CandidatePersonIdsJson=JsonSerializer.Serialize(new[]{person.PublicId}),DependencyRevision="revision"});
        await setup.SaveChangesAsync();

        await using var db=fixture.CreateContext();var service=new AccountDiscoveryService(db,null!,null!,null!,null!,null!);
        await db.Database.OpenConnectionAsync();var sql=(SqlConnection)db.Database.GetDbConnection();sql.StatisticsEnabled=true;sql.ResetStatistics();
        var first=await service.ReadRunTableAsync(run.PublicId,new(PageSize:100,ContextId:executions[^1].PublicId));
        Assert.Equal(221,first.Total);Assert.Equal(100,first.Items.Count);
        Assert.Equal(executions.Take(100).Select(row=>row.PublicId),first.Items.Select(row=>row.Id));
        Assert.Equal(10000,first.Items[0].CoverageCount);
        Assert.Equal(JsonSerializer.Serialize(diagnostic),JsonSerializer.Serialize(first.Items[0].Diagnostic));
        Assert.Equal(executions[^1].PublicId,Assert.Single(first.ContextItems).Id);
        Assert.True(Assert.IsType<long>(sql.RetrieveStatistics()["BytesReceived"])<4_000_000,
            "La tabla no debe transferir la captura de cobertura ni insumos de toda la población.");
        var last=await service.ReadRunTableAsync(run.PublicId,new(Page:99,PageSize:100));
        Assert.Equal(3,last.Page);Assert.Equal(executions.Skip(200).Select(row=>row.PublicId),last.Items.Select(row=>row.Id));
        var searched=await service.ReadRunTableAsync(run.PublicId,new(Search:"identificador externo",Status:"knownaccountsonly"));
        Assert.Equal(45,searched.Total);
        var counted=await service.ReadRunTableAsync(run.PublicId,new(SortBy:"coverage",SortDir:"desc"));
        Assert.Equal(executions[0].PublicId,counted.Items[0].Id);Assert.Equal(10000,counted.Items[0].CoverageCount);
        var scoped=await service.ReadRunTableAsync(Guid.NewGuid(),new(ContextId:executions[0].PublicId));
        Assert.Empty(scoped.Items);Assert.Empty(scoped.ContextItems);Assert.Equal(0,scoped.Total);

        sql.ResetStatistics();
        var page=await service.ReadCoveragePageAsync(executions[0].PublicId,1,100);
        Assert.Equal(10000,page.Total);Assert.Equal(JsonSerializer.Serialize(coverage.Take(100)),JsonSerializer.Serialize(page.Items));
        var end=await service.ReadCoveragePageAsync(executions[0].PublicId,100,100);
        Assert.Equal(JsonSerializer.Serialize(coverage.Skip(9900)),JsonSerializer.Serialize(end.Items));
        var ordered=await service.ReadCoveragePageAsync(executions[0].PublicId,1,100,"includedAccounts","desc");
        Assert.All(ordered.Items,row=>Assert.Equal(2,row.IncludedAccounts));
        var observations=await service.ReadObservationsAsync(executions[0].PublicId,1,100);
        var candidate=Assert.Single(Assert.Single(observations.Items).Candidates);
        Assert.Equal("revision-histórica",candidate.FrozenInput.Revision);Assert.Equal("Nombre Actual",candidate.CurrentPersonName);
        Assert.True(Assert.IsType<long>(sql.RetrieveStatistics()["BytesReceived"])<4_000_000);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ReadRunAsync(run.PublicId));
        await Assert.ThrowsAsync<AccountNamePolicyException>(()=>service.ReadRunTableAsync(run.PublicId,new(PageSize:101)));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.ReadCoveragePageAsync(executions[0].PublicId,1,100,cancellationToken:cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());

        await fixture.StartAsync<AccountDiscoveriesController>(services=>new AccountDiscoveriesController(new AccountDiscoveryService(
            services.GetRequiredService<SataxisDbContext>(),null!,null!,null!,null!,null!)));
        fixture.SetRole("SUPER_ADMIN");
        var http=await fixture.Client.GetFromJsonAsync<AccountDiscoveryRunTablePage>($"/api/accountdiscoveries/runs/{run.PublicId}/table?pageSize=100");
        Assert.Equal(100,http!.Items.Count);Assert.Equal(221,http.Total);
    }
}
