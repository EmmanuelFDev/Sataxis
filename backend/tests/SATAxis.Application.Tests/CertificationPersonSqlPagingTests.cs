using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonSqlPagingTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task FrozenContextsWeightedMetricsGlobalFiltersAndSqlPagesMatchTheCanonicalView()
    {
        await using var fixture=new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var company=new Company { Code="PERSON-SQL",Name="Empresa de Personas" };
        var otherCompany=new Company { Code="PERSON-OTHER",Name="Otra Empresa" };
        var campaign=new CertificationCampaign { Code="PERSON-SQL",Name="Campaña de Personas" };
        db.AddRange(company,otherCompany,campaign); await db.SaveChangesAsync();
        var people=Enumerable.Range(0,137).Select(i=>new Person { EmployeeNumber=$"PS-{i:D3}",FirstName="Catálogo",LastName=$"Actual {i}",
            CompanyId=i%2==0?company.Id:otherCompany.Id }).ToArray();
        db.AddRange(people); await db.SaveChangesAsync();
        var instant=new DateTimeOffset(2026,11,1,1,15,0,TimeSpan.Zero);
        var run=new CertificationCampaignRun { CertificationCampaignId=campaign.Id,RunNumber="PERSON-SQL-1",StartedAt=instant,
            Status=CertificationCampaignRunStatuses.PendingVerification };
        db.Add(run); await db.SaveChangesAsync();
        string[] names=["Ana","Ána","ana","Ñora","Nora","Zoë","Zoe","","  ","A-2","A 2","中","🙂"];
        var contexts=people.Select((p,i)=>new CertificationPersonContextSnapshot(p.Id,p.PublicId,p.CompanyId,
            names[i%names.Length],$"L-{137-i:D3}",instant.AddDays(i%4),
            i%3==0?[]:[new(i+1,i%2==0,i+1,"POS",i%7==0?"":"Posición "+names[i%names.Length],[new(i+1,"UNI","Área "+(i%4))])],
            [new(i+1,"LAB",i%17==0?"Labor especial":"Labor general",[])],
            i%5==0?[]:[new(i+1,i+1,"AGI","Agile congelado","Squad",i+1,"SQ","Equipo histórico",null,"","")])).ToArray();
        var outcomes=new Dictionary<long,CertificationPersonAccessOutcome[]>();
        var sequence=0;
        for(var i=0;i<people.Length;i++)
        {
            CertificationPersonAccessOutcome[] values=(i%5) switch {
                0=>[new("Compliant",AccessKind:CertificationAccessKinds.TechnicalRole),new("Compliant",AccessKind:CertificationAccessKinds.TechnicalRole),new(" compliant ")],
                1=>[new("Missing")],
                2=>[new("NotEvaluable",i%3==0?"MissingRecipientAccount":i%3==1?"missingrecipientaccount":" MissingRecipientAccount ")],
                3=>[],
                _=>[new("Excess",AccessKind:CertificationAccessKinds.PlatformAccount)] };
            outcomes.Add(people[i].Id,values);
            foreach(var value in values)
                db.Add(new CertificationItem { CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=++sequence,
                    CanonicalAccessKey=$"person-sql-{sequence}",
                    PersonId=people[i].Id,AccessKind=value.AccessKind,AccessComparisonResult=value.ComparisonResult!,
                    AccessEvaluationEvidenceJson=JsonSerializer.Serialize(new { eVaLuAtIoNrEaSoNcOdE=value.EvaluationReasonCode,
                        unused=i==0&&sequence==1?new string('x',2_100_000):"" }) });
        }
        run.ScopeSnapshotJson=JsonSerializer.Serialize(new Dictionary<string,object> { ["PeRsOnCoNtExTs"]=contexts });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service=Service(db,new Actor(null,[SysRoleCodes.SuperAdministrator]));
        var expected=CertificationPersonResultProjector.Project(contexts,outcomes,null,true);
        var ordering=typeof(ReportService).Assembly.GetType("SATAxis.Infrastructure.Services.CertificationPersonResultOrdering")!
            .GetMethod("Order",BindingFlags.Public|BindingFlags.Static)!;
        await db.Database.OpenConnectionAsync();
        var connection=(SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled=true; connection.ResetStatistics();
        foreach(var sort in new[] { "person","formal","capturedat","status" })
        foreach(var direction in new[] { "asc","desc" })
        {
            var ordered=(List<CertificationPersonResult>)ordering.Invoke(null,[expected,sort,direction])!;
            var page=await service.GetPersonResultsAsync(run.PublicId,new(2,100,"","",sort,direction));
            Assert.NotNull(page); Assert.Equal(137,page.TotalCount); Assert.Equal(37,page.Items.Count);
            Assert.Equal(JsonSerializer.Serialize(ordered.Skip(100)),JsonSerializer.Serialize(page.Items));
            Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<2_100_000,
                "La consulta no debe transferir el payload de evidencia que no necesita.");
            connection.ResetStatistics();
        }
        var contains=typeof(CertificationCampaignApplicationService).GetMethod("PersonResultContains",BindingFlags.NonPublic|BindingFlags.Static)!;
        var searched=expected.Where(x=>(bool)contains.Invoke(null,[x,"Labor especial"])!).ToList();
        var filtered=await service.GetPersonResultsAsync(run.PublicId,new(1,100,"Labor especial",CertificationPersonResultStatuses.WithFindings));
        Assert.Equal(searched.Count,filtered!.Counts.Total);
        Assert.Equal(searched.Count(x=>x.Metrics.Status==CertificationPersonResultStatuses.WithFindings),filtered.TotalCount);
        Assert.All(filtered.Items,x=>Assert.Contains(x.Person.PersonId,searched.Select(y=>y.Person.PersonId)));
        var empty=await service.GetPersonResultsAsync(run.PublicId,new(999,100,"Sin coincidencias"));
        Assert.Empty(empty!.Items); Assert.Equal(1,empty.Page); Assert.Equal(0,empty.Counts.Total);
        var mapPopulation=expected.Where(x=>x.Metrics.Status!=CertificationPersonResultStatuses.CoverageIncomplete).ToList();
        var mapOrder=(List<CertificationPersonResult>)ordering.Invoke(null,[mapPopulation,"person","asc"])!;
        var mapPage=await service.GetPersonResultsAsync(run.PublicId,new(PageSize:28,SortBy:"person",ExcludeIncomplete:true));
        Assert.NotNull(mapPage); Assert.Equal(mapPopulation.Count,mapPage.TotalCount);
        Assert.Equal(137,mapPage.Counts.Total); Assert.Equal(28,mapPage.Items.Count);
        Assert.Equal(JsonSerializer.Serialize(mapOrder.Take(28)),JsonSerializer.Serialize(mapPage.Items));
        Assert.Equal(mapPopulation.Max(x=>x.Metrics.TotalDeviationCount),mapPage.MaximumDeviationCount);
        var mapLast=await service.GetPersonResultsAsync(run.PublicId,new(Page:999,PageSize:28,SortBy:"person",ExcludeIncomplete:true));
        Assert.Equal(JsonSerializer.Serialize(mapOrder.Skip((mapLast!.Page-1)*28)),JsonSerializer.Serialize(mapLast.Items));
        Assert.Equal(mapPage.MaximumDeviationCount,mapLast.MaximumDeviationCount);
        var incompleteMap=await service.GetPersonResultsAsync(run.PublicId,new(Status:CertificationPersonResultStatuses.CoverageIncomplete,ExcludeIncomplete:true));
        Assert.Empty(incompleteMap!.Items); Assert.Equal(0,incompleteMap.TotalCount); Assert.Equal(0,incompleteMap.MaximumDeviationCount);
        var buildAll=typeof(CertificationCampaignApplicationService).GetMethod("BuildPersonResultsAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var all=await (Task<List<CertificationPersonResult>>)buildAll.Invoke(service,[run,null,CancellationToken.None])!;
        Assert.Equal(JsonSerializer.Serialize(expected),JsonSerializer.Serialize(all));
        foreach(var scopeJson in new[] { "{}", "{\"personContexts\":[{\"personId\":\"inválido\"}]}" })
        {
            var fallbackRun=await db.CertificationCampaignRuns.SingleAsync(x=>x.Id==run.Id);
            fallbackRun.ScopeSnapshotJson=scopeJson; await db.SaveChangesAsync();
            var fallback=await service.GetPersonResultsAsync(run.PublicId,new(1,100));
            Assert.Equal(outcomes.Count(x=>x.Value.Length>0),fallback!.TotalCount);
            Assert.All(fallback.Items,row=>
            {
                Assert.False(row.HistoricalContextAvailable);
                Assert.Equal(JsonSerializer.Serialize(CertificationPersonResultSemantics.Consolidate(outcomes[row.Person.PersonId])),
                    JsonSerializer.Serialize(row.Metrics));
                Assert.Contains("Catálogo",row.Person.PersonName);
            });
        }
        var restoredRun=await db.CertificationCampaignRuns.SingleAsync(x=>x.Id==run.Id);
        restoredRun.ScopeSnapshotJson=JsonSerializer.Serialize(new { personContexts=contexts }); await db.SaveChangesAsync();
        var reader=new SysUser { Username="lector-personas",Email="lector@personas.example.test",PersonId=people[0].Id,IsActive=true };
        db.Add(reader); await db.SaveChangesAsync();
        Assert.Null(await Service(db,new Actor(reader.PublicId,[])).GetPersonResultsAsync(run.PublicId,new()));
        campaign=await db.CertificationCampaigns.SingleAsync(x=>x.Id==campaign.Id);
        campaign.CompanyId=company.Id; await db.SaveChangesAsync();
        var scoped=await Service(db,new Actor(reader.PublicId,[])).GetPersonResultsAsync(run.PublicId,new(1,100));
        Assert.Equal(contexts.Count(x=>x.CompanyId==company.Id),scoped!.TotalCount);
        Assert.All(scoped.Items,x=>Assert.Equal(company.Id,x.Person.CompanyId));
        Assert.Null(await Service(db,new Actor(Guid.NewGuid(),[])).GetPersonResultsAsync(run.PublicId,new()));
    }

    private static CertificationCampaignApplicationService Service(SATAxis.Infrastructure.Data.SataxisDbContext db,ICurrentSysUserService actor)
        =>new(db,null!,null!,null!,null!,actor);

    private sealed record Actor(Guid? SysUserPublicId,IReadOnlyList<string> Roles):ICurrentSysUserService
    {
        public string Username=>"prueba-personas";
        public string IpAddress=>"127.0.0.1";
        public string UserAgent=>"Prueba SQL";
        public string CorrelationId=>"prueba-personas";
        public string RequestPath=>"/prueba/personas";
        public string HttpMethod=>"GET";
    }
}
