using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationLegacyReadBudgetSqlTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task CompleteBodiesHaveABudgetWhileProgressAndRetryAdmissionDoNotReadThem()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="LEGACY-BUDGET",Name="Presupuesto de lectura"};
        setup.Add(campaign);await setup.SaveChangesAsync();
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="LEGACY-BUDGET-1",
            Status="Completed",FinishedAt=DateTimeOffset.UtcNow};
        setup.Add(run);await setup.SaveChangesAsync();
        var item=new CertificationItem{CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,
            CanonicalAccessKey="legacy-budget",AccessCode="P-1",AccessComparisonResult="Compliant"};
        var occurrence=new CertificationCampaignEvent{CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,Stage="Evidence",Message="Captura completa",OccurredAt=DateTimeOffset.UtcNow};
        setup.AddRange(item,occurrence);await setup.SaveChangesAsync();
        await using var db=fixture.CreateContext();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        Assert.NotNull(await service.GetRunAsync(run.PublicId));Assert.NotNull(await service.GetRunLiveAsync(run.PublicId));
        var wide=new string('x',6_100_000);
        await db.CertificationItems.Where(row=>row.Id==item.Id).ExecuteUpdateAsync(update=>update.SetProperty(row=>row.ExpectedAccessSourcesJson,wide));
        await db.CertificationCampaignEvents.Where(row=>row.Id==occurrence.Id).ExecuteUpdateAsync(update=>update.SetProperty(row=>row.Message,wide));
        Assert.Contains("capacidad de lectura",(await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetRunAsync(run.PublicId))).Message);
        Assert.Contains("capacidad de lectura",(await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetLatestRunAsync())).Message);
        Assert.Contains("capacidad de lectura",(await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetRunLiveAsync(run.PublicId))).Message);
        await db.Database.OpenConnectionAsync();var connection=(SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled=true;connection.ResetStatistics();
        Assert.NotNull(await service.GetRunProgressAsync(run.PublicId));
        var retry=await service.RequestRetryFailedSourcesAsync(run.PublicId,"Verificación de lectura acotada",null!);
        Assert.Equal(UseCaseHttpStatus.BadRequest,retry.Status);
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<4_000_000,
            "Seguimiento y admisión no deben descargar los cuerpos del detalle ni los eventos.");
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task CompleteHierarchyChecksDerivedBranchesBeforeExpandingFrozenPeople()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="LEGACY-BRANCHES",Name="Ramas derivadas"};
        var platform=new TechnicalPlatform{Code="LEGACY-PL",Name="Plataforma histórica"};
        var applications=Enumerable.Range(0,30).Select(index=>new BusinessApplication{Code="LEGACY-APP-"+index,Name="Aplicación "+index}).ToArray();
        setup.AddRange(campaign,platform);setup.AddRange(applications);await setup.SaveChangesAsync();
        var instant=DateTimeOffset.UtcNow;
        var people=Enumerable.Range(1,2000).Select(index=>new CertificationPersonContextSnapshot(index,Guid.NewGuid(),null,
            "Persona histórica "+index,"L-"+index,instant,[],[],[])).ToArray();
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="LEGACY-BRANCHES-1",Status="Completed",FinishedAt=instant,
            ScopeSnapshotJson=JsonSerializer.Serialize(new{personContexts=people})};
        setup.Add(run);await setup.SaveChangesAsync();
        setup.AddRange(applications.Select((application,index)=>new CertificationItem{CertificationCampaignId=campaign.Id,
            CertificationCampaignRunId=run.Id,SequenceNumber=index,TechnicalPlatformId=platform.Id,BusinessApplicationId=application.Id,
            CanonicalAccessKey="legacy-branch-"+index,AccessCode="P-"+index,AccessComparisonResult="Compliant"}));
        await setup.SaveChangesAsync();
        await using var db=fixture.CreateContext();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var legacy=await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetHierarchyPersonAccessDetailAsync(run.PublicId,"rama",people[0].PersonPublicId));
        Assert.Contains("capacidad de consulta completa heredada",legacy.Message);
        var pdf=await Assert.ThrowsAsync<InvalidOperationException>(()=>service.GetPdfDataAsync(run.PublicId));
        Assert.Contains("capacidad de exportación PDF",pdf.Message);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
