using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonSqlPagingTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task GlobalOverviewCountsMatchCanonicalProjectionAcrossWindowsAndUnattributedItems()
    {
        await using var fixture=new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var company=new Company { Code="OVERVIEW",Name="Empresa del resumen" };
        var other=new Company { Code="OVERVIEW-OTHER",Name="Otra Empresa" };
        db.AddRange(company,other); await db.SaveChangesAsync();
        var campaign=new CertificationCampaign { Code="OVERVIEW",Name="Resumen SQL",CompanyId=company.Id };
        var people=Enumerable.Range(0,46).Select(index=>new Person { EmployeeNumber=$"OV-{index:D3}",
            FirstName="Persona",LastName=$"{index:D3}",CompanyId=index%2==0?company.Id:other.Id }).ToArray();
        db.Add(campaign); db.AddRange(people); await db.SaveChangesAsync();
        var instant=new DateTimeOffset(2026,11,1,0,0,0,TimeSpan.Zero);
        CertificationEvidenceSourceResult[] sources=
        [
            new(Guid.NewGuid(),"S1","Fuente completa","SqlServer","Completed",null,1,1,0,0,instant,"",AbsenceEvidenceComplete:true),
            new(Guid.NewGuid(),"S2","Fuente parcial","SqlServer","Completed",null,1,1,0,1,instant,"",AbsenceEvidenceComplete:false),
            new(Guid.NewGuid(),"S3","Fuente fallida","SqlServer","Failed",null,0,0,1,0,instant,""),
            new(Guid.NewGuid(),"S4","Fuente no aplicable","SqlServer","NotApplicable",null,0,0,0,0,instant,"")
        ];
        var run=new CertificationCampaignRun { CertificationCampaignId=campaign.Id,RunNumber="OVERVIEW-1",StartedAt=instant,
            Status=CertificationCampaignRunStatuses.PendingVerification,EvidenceSourcesJson=JsonSerializer.Serialize(sources) };
        db.Add(run); await db.SaveChangesAsync();
        var contexts=people.Take(44).Select(person=>new CertificationPersonContextSnapshot(person.Id,person.PublicId,
            person.CompanyId,"Nombre histórico "+person.EmployeeNumber,person.EmployeeNumber,instant,[],[],[])).ToArray();
        run.ScopeSnapshotJson=JsonSerializer.Serialize(new { personContexts=contexts });
        string[] results=["Compliant","Missing"," missing ","Excess","Forbidden","Orphan","Unmapped","NotEvaluable","NotApplicable","Otro","Missing "];
        string[] kinds=[CertificationAccessKinds.TechnicalRole,CertificationAccessKinds.TechnicalPermission,
            CertificationAccessKinds.PlatformAccount,"technicalrole"];
        var items=new List<CertificationItem>();
        var outcomes=new Dictionary<long,CertificationPersonAccessOutcome[]>();
        var sequence=0;
        foreach(var person in people.Take(45))
        {
            var values=new List<CertificationPersonAccessOutcome>();
            for(var number=0;number<130;number++)
            {
                var result=results[number%results.Length];
                var kind=kinds[number%kinds.Length];
                var reason=$"Motivo-{number:D3}";
                values.Add(new(result,reason,kind));
                items.Add(Item(person.Id,result,kind,reason,person==people[0]&&number==0));
            }
            outcomes[person.Id]=values.ToArray();
        }
        items.Add(Item(null,"Missing",CertificationAccessKinds.TechnicalPermission,"Sin Persona",false));
        items.Add(Item(null,"Excess",CertificationAccessKinds.PlatformAccount,"Cuenta sin Persona",false));
        db.AddRange(items); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service=Service(db,new Actor(null,[SysRoleCodes.SuperAdministrator]));
        var evaluations=items.Select(item=>CertificationEvaluationProjector.Project(item,sources)).ToArray();
        var population=CertificationPersonResultProjector.Project(contexts,outcomes,company.Id,true);
        var oracle=CertificationRunOverviewProjector.Project(evaluations,population,sources);
        var expected=JsonNode.Parse(JsonSerializer.Serialize(oracle))!.AsObject(); expected.Remove("IncidentGroups");
        expected["IncidentCount"]=oracle.IncidentGroups.Sum(group=>group.IncidentCount);
        await db.Database.OpenConnectionAsync();
        var connection=(SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled=true; connection.ResetStatistics();
        var actual=await service.ReadRunOverviewCountsSqlAsync(run.PublicId);
        Assert.NotNull(actual);
        Assert.True(JsonNode.DeepEquals(expected,JsonNode.Parse(JsonSerializer.Serialize(actual))),
            $"Esperado: {expected.ToJsonString()}\nObtenido: {JsonSerializer.Serialize(actual)}");
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<6_100_000,
            "El resumen no debe transferir el payload de evidencia que no necesita.");
        var header=await service.GetRunHeaderAsync(run.PublicId);
        Assert.NotNull(header);
        Assert.Equal(actual,header.Overview);
        // El lector completo ahora rechaza una fila fuera de capacidad. La
        // cabecera anterior ya probó que no descargó ese cuerpo ajeno.
        Assert.Contains("capacidad de lectura",(await Assert.ThrowsAsync<InvalidOperationException>(
            ()=>service.GetRunAsync(run.PublicId))).Message);
        var compactEvidence=JsonNode.Parse(items[0].AccessEvaluationEvidenceJson)!.AsObject();
        compactEvidence.Remove("unused");
        var compactEvidenceJson=compactEvidence.ToJsonString();
        await db.CertificationItems.Where(item=>item.Id==items[0].Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(item=>item.AccessEvaluationEvidenceJson,compactEvidenceJson));
        var legacy=await service.GetRunAsync(run.PublicId);
        Assert.NotNull(legacy);
        Assert.Equal(JsonSerializer.Serialize(legacy.Run),JsonSerializer.Serialize(header.Run));
        Assert.Equal(JsonSerializer.Serialize(legacy.EvidenceSources),JsonSerializer.Serialize(header.EvidenceSources));
        Assert.Equal(JsonSerializer.Serialize(legacy.CampaignScope),JsonSerializer.Serialize(header.CampaignScope));
        Assert.Equal(legacy.ScopeSelectionSummary,header.ScopeSelectionSummary);
        Assert.Equal(legacy.CertificationEvidencePackage,header.CertificationEvidencePackage);
        var fallbackFindings=items.Where(item=>item.AccessKind is "TechnicalRole" or "TechnicalPermission")
            .Where(item=>new[]{"missing","excess","forbidden","orphan","unmapped"}.Contains(item.AccessComparisonResult.ToLowerInvariant())).ToArray();
        var low=fallbackFindings.Count(item=>item.Criticality=="");
        Assert.Equal(fallbackFindings.Length,header.FindingSeverities.Critical+header.FindingSeverities.High
            +header.FindingSeverities.Medium+header.FindingSeverities.Low);
        Assert.Equal(low,header.FindingSeverities.Low);
        Assert.Equal(fallbackFindings.Length,header.FindingSeverities.Medium);
        db.AccessDeviations.AddRange(new[]{"Critical","ALTA","medio","sin clasificar"}.Select((severity,index)=>new AccessDeviation
            {CertificationItemId=items[index].Id,DeviationNumber="OV-SEVERITY-"+index,Severity=severity,Status="Open",DeviationType="Excess"}));
        await db.SaveChangesAsync();db.ChangeTracker.Clear();
        Assert.Equal(new CertificationFindingSeverityCounts(1,1,1,1),(await service.GetRunHeaderAsync(run.PublicId))!.FindingSeverities);
        var shape=JsonSerializer.SerializeToElement(header);
        foreach(var field in new[] { "Evaluations","PersonResults","AccessDeviations","Remediations","Incidents","Coverage","Events","EventDetails" })
            Assert.False(shape.TryGetProperty(field,out _),$"La cabecera no debe transportar {field}.");
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Null(await service.ReadRunOverviewCountsSqlAsync(Guid.NewGuid()));
        Assert.Null(await Service(db,new Actor(Guid.NewGuid(),[])).ReadRunOverviewCountsSqlAsync(run.PublicId));
        using var cancelled=new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.ReadRunOverviewCountsSqlAsync(run.PublicId,cancelled.Token));

        CertificationItem Item(long? person,string result,string kind,string reason,bool wide)
            =>new() { CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=++sequence,
                CanonicalAccessKey=$"overview-{sequence}",PersonId=person,AccessKind=kind,AccessComparisonResult=result,
                AccessEvaluationEvidenceJson=JsonSerializer.Serialize(new { evaluationReasonCode=reason,
                    unused=wide?new string('x',6_100_000):"" }) };
    }
}
