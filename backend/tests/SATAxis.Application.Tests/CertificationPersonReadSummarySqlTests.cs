using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonReadSummarySqlTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task SummaryScopesCausesBeforeConsolidationAndDoesNotReadAccessBodiesOrOtherPeople()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="PERSON-READ",Name="Resumen de Persona"};
        var platform=new TechnicalPlatform{Code="PERSON-READ-PL",Name="Plataforma actual"};
        var app=new BusinessApplication{Code="PERSON-READ-A",Name="Aplicación A actual"};
        var secondApp=new BusinessApplication{Code="PERSON-READ-B",Name="Aplicación B actual"};
        var person=new Person{EmployeeNumber="PERSON-READ-P",FirstName="Nombre actual"};
        var withoutAccess=new Person{EmployeeNumber="PERSON-READ-NONE",FirstName="Sin accesos"};
        var foreign=new Person{EmployeeNumber="PERSON-READ-OTHER",FirstName="Fuera de población"};
        setup.AddRange(campaign,platform,app,secondApp,person,withoutAccess,foreign);await setup.SaveChangesAsync();
        var account=new Account{PersonId=person.Id,TechnicalPlatformId=platform.Id,Username="cuenta-persona"};
        setup.Add(account);await setup.SaveChangesAsync();
        var connector=Guid.NewGuid();
        var scope=new[]{new CertificationHierarchyTechnicalApplication(platform.Id,platform.Code,"Plataforma histórica",app.Id,app.Code,"Aplicación A histórica",[connector]),
            new CertificationHierarchyTechnicalApplication(platform.Id,platform.Code,"Plataforma histórica",secondApp.Id,secondApp.Code,"Aplicación B histórica",[connector])};
        var contexts=new[]{person,withoutAccess}.Select(value=>new CertificationPersonContextSnapshot(value.Id,value.PublicId,null,
            "Histórico "+value.EmployeeNumber,value.EmployeeNumber,DateTimeOffset.UtcNow,[],[],[])).ToArray();
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="PERSON-READ-1",
            ScopeSnapshotJson=JsonSerializer.Serialize(new{personContexts=contexts,technicalScopeApplications=scope})};
        setup.Add(run);await setup.SaveChangesAsync();
        var recipient=new CertificationRecipientResolutionSnapshot("Resolved","",app.PublicId,app.Code,app.Name,connector,"C","Conector histórico",1,
            account.PublicId,account.Username,"NotFound","","","scope");
        var items=Enumerable.Range(0,131).Select(index=>new CertificationItem{
            CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=index+1,PersonId=person.Id,AccountId=account.Id,
            TechnicalPlatformId=platform.Id,BusinessApplicationId=index%2==0?app.Id:secondApp.Id,CanonicalAccessKey="person-read-"+index,
            AccessCode="P-"+index,AccessDisplayName=index==4?"Árbol 2":index==6?"arbol 10":"Acceso "+index,IsExpectedAccess=true,
            EvaluationExplanation=index%3==0?"":"Explicación "+index,
            AccessComparisonResult=index==1?CertificationAccessComparisonResults.Missing:CertificationAccessComparisonResults.NotEvaluable,
            AccessEvaluationEvidenceJson=JsonSerializer.Serialize(new{
                evaluationReasonCode=index%2==0?CertificationEvaluationReasonCodes.ExternalAccountAbsent:CertificationEvaluationReasonCodes.MissingRecipientAccount,
                recipientResolution=index%2==0?recipient:recipient with{BusinessApplicationId=secondApp.PublicId,
                    BusinessApplicationCode=secondApp.Code,BusinessApplicationName=secondApp.Name}})}).ToArray();
        var discovery=new CertificationItem{CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=132,
            PersonId=person.Id,TechnicalPlatformId=platform.Id,AccessKind=CertificationAccessKinds.AccountDiscovery,
            AccessCode="DISCOVERY_"+connector.ToString("N"),CanonicalAccessKey="person-discovery",AccessComparisonResult=CertificationAccessComparisonResults.NotEvaluable,
            EvaluationExplanation="Causa histórica de descubrimiento."};
        var other=new CertificationItem{CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=133,
            PersonId=foreign.Id,TechnicalPlatformId=platform.Id,BusinessApplicationId=app.Id,CanonicalAccessKey="foreign-person"};
        setup.AddRange(items);setup.AddRange(discovery,other);await setup.SaveChangesAsync();
        setup.Add(new AccessDeviation{CertificationItemId=items[1].Id,DeviationNumber="PERSON-READ-CASE"});await setup.SaveChangesAsync();
        await using var db=fixture.CreateContext();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var nominal=await service.GetPersonAccessDetailAsync(run.PublicId,person.PublicId);Assert.NotNull(nominal);
        var all=await service.GetRunAsync(run.PublicId);Assert.NotNull(all);
        var route=CertificationHierarchyProjection.SearchPersonRoutes(run.PublicId,person.EmployeeNumber,1,50,
            all.Evaluations,all.PersonResults!,scope,[]).Items.Single(row=>row.Path.Any(node=>node.Code==app.Code));
        var branch=await service.GetHierarchyPersonAccessDetailAsync(run.PublicId,route.RouteKey,person.PublicId);Assert.NotNull(branch);
        var noAccessRoute=CertificationHierarchyProjection.SearchPersonRoutes(run.PublicId,withoutAccess.EmployeeNumber,1,50,
            all.Evaluations,all.PersonResults!,scope,[]).Items.First();
        await AssertAccessPagesAsync(service,run.PublicId,person.PublicId,nominal,branch);
        var wide=new string('x',6_100_000);
        await db.CertificationItems.Where(item=>item.Id==items[0].Id).ExecuteUpdateAsync(update=>update
            .SetProperty(item=>item.ExpectedAccessSourcesJson,wide).SetProperty(item=>item.EffectiveCapabilitiesSnapshotJson,wide));
        await db.CertificationItems.Where(item=>item.Id==other.Id).ExecuteUpdateAsync(update=>update.SetProperty(item=>item.AccessEvaluationEvidenceJson,wide));
        await db.Database.OpenConnectionAsync();var connection=(SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled=true;connection.ResetStatistics();
        var actual=await service.GetPersonReadSummaryAsync(run.PublicId,person.PublicId);Assert.NotNull(actual);
        Assert.Equal(JsonSerializer.Serialize(nominal.PersonResult),JsonSerializer.Serialize(actual.PersonResult));
        Assert.Equal(nominal.Accesses.Count,actual.AccessCount);Assert.Equal(nominal.AccessDeviations.Count,actual.DeviationCount);
        Assert.Equal(nominal.Incidents!.Count,actual.IncidentCount);Assert.Equal("",actual.NodeKey);
        var scoped=await service.GetPersonReadSummaryAsync(run.PublicId,person.PublicId,route.RouteKey);Assert.NotNull(scoped);
        Assert.Equal(JsonSerializer.Serialize(branch.Metrics),JsonSerializer.Serialize(scoped.PersonResult.Metrics));
        Assert.Equal(branch.Accesses.Count,scoped.AccessCount);Assert.Equal(branch.AccessDeviations.Count,scoped.DeviationCount);
        Assert.Equal(branch.Incidents!.Count,scoped.IncidentCount);Assert.Equal(branch.TechnicalPlatformName,scoped.TechnicalPlatformName);
        Assert.Equal(branch.ApplicationName,scoped.ApplicationName);
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<4_000_000,
            "La cabecera no debe descargar los cuerpos de acceso ni evaluaciones ajenas a la Persona.");
        connection.ResetStatistics();
        var narrow=await service.GetPersonAccessPageAsync(run.PublicId,person.PublicId,new(Search:"P-130",SortBy:"access"));
        Assert.Equal(1,narrow!.Total);Assert.Equal(items[130].PublicId,narrow.Items.Single().Evaluation.CertificationItemId);
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<4_000_000,
            "Filtrar una página no debe descargar fuentes y capacidades de los accesos descartados.");
        var none=await service.GetPersonReadSummaryAsync(run.PublicId,withoutAccess.PublicId,noAccessRoute.RouteKey);
        Assert.Equal(CertificationPersonResultStatuses.NoApplicableAccess,none!.PersonResult.Metrics.Status);
        Assert.Equal(0,none.AccessCount);Assert.Equal(0,none.IncidentCount);Assert.Equal(0,none.DeviationCount);
        Assert.Null(await service.GetPersonReadSummaryAsync(run.PublicId,foreign.PublicId));
        Assert.Null(await service.GetPersonReadSummaryAsync(run.PublicId,person.PublicId,"otra-rama"));
        Assert.Null(await service.GetPersonReadSummaryAsync(Guid.NewGuid(),person.PublicId));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.GetPersonReadSummaryAsync(run.PublicId,person.PublicId,cancellationToken:cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
