using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationHierarchyRouteGroupsSqlTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task EqualNameAndEmployeeGroupsKeepFullPathOrderAcrossPageBoundaries()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="ROUTE-GROUP",Name="Empates de rutas"};
        var platform=new TechnicalPlatform{Code="ROUTE-GROUP",Name="Plataforma"};
        var apps=Enumerable.Range(0,3).Select(index=>new BusinessApplication{Code="ROUTE-"+index,Name="Aplicación "+index}).ToArray();
        var people=Enumerable.Range(0,3).Select(index=>new Person{EmployeeNumber="REAL-"+index,FirstName="Nombre actual "+index}).ToArray();
        db.AddRange(campaign,platform);db.AddRange(apps);db.AddRange(people);await db.SaveChangesAsync();
        var at=DateTimeOffset.UtcNow;
        var contexts=people.Select((person,index)=>new CertificationPersonContextSnapshot(person.Id,person.PublicId,null,
            index<2?"Persona histórica":"Persona posterior",index<2?"EMPATE":"ZZZ",at,
            [new(index+1,true,10,"POS","Posición",[new(20,"UNI","Unidad")])],
            [new(30,"ROL","Rol",[new(CertificationLaborRoleOriginTypes.Position,10,"Posición")]),
             new(31,"OTRO","Adicional",[new(CertificationLaborRoleOriginTypes.Additional,31,"Adicional")])],[])).ToArray();
        var scope=apps.Select(app=>new CertificationHierarchyTechnicalApplication(platform.Id,platform.Code,platform.Name,
            app.Id,app.Code,app.Name,[])).ToArray();
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="ROUTE-GROUP-1",
            ScopeSnapshotJson=JsonSerializer.Serialize(new{personContexts=contexts,technicalScopeApplications=scope})};
        db.Add(run);await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var population=contexts.Select(context=>new CertificationPersonResult(context,new CertificationPersonResultSemantics.Accumulator().Build(),true)).ToArray();
        foreach(var page in new[]{1,2,3,99})
        {
            var expected=CertificationHierarchyProjection.SearchPersonRoutes(run.PublicId,"Persona",page,5,[],population,scope,[]);
            var actual=await service.SearchHierarchyPersonRoutesAsync(run.PublicId,"Persona",page,5);
            Assert.Equal(JsonSerializer.Serialize(expected),JsonSerializer.Serialize(actual));
        }
    }
}
