using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationRunFindingPagingSqlTests
{
    private static CertificationAccessDeviationView PresentationCase() => new(Guid.Empty,Guid.Empty,"DES-1",
        "MissingRequiredAccess","Open","High","Esperado por FormalPositionRole: Unidad; DirectAssignment: permiso; Código DirectAssignment: externo.",
        "Investigate",1,2,3,42,4,"Persona","1","cuenta","Plataforma","Aplicación","Permiso","MissingRequiredAccess","Acceso faltante",
        AccessDisplayName:"Permiso",AccessCode:"PERMISO");

    [Fact]
    public void AccessLabelsKeepTranslatedOriginsAndExternalCodes()
    {
        var row=CertificationRunFindingPresenter.Project(PresentationCase(),"TechnicalPermission");
        Assert.Equal("access",row.Category);Assert.Equal("Alta",row.CriticalityLabel);Assert.Equal("Abierto",row.StatusLabel);
        Assert.Equal("Acceso faltante: Permiso (PERMISO)",row.ResultTitle);Assert.Equal("Investigar",row.RecommendationLabel);
        Assert.Equal("Esperado por posición y rol laboral: Unidad; asignación directa: permiso; Código DirectAssignment: externo.",row.Explanation);
        Assert.Contains("desvios de accesos",row.SearchText);
    }

    [Theory]
    [InlineData("ForbiddenAccess")]
    [InlineData("OrphanAccount")]
    public void AccountLabelsKeepCurrentVisibilityAndRiskState(string type)
    {
        var row=CertificationRunFindingPresenter.Project(PresentationCase() with {Type=type,FindingType=type,
            Status="AcceptedRisk",Severity="None",AccessDisplayName="",Recommendation=""},"PlatformAccount");
        Assert.Equal("account",row.Category);Assert.Equal("Sin criticidad",row.CriticalityLabel);Assert.Equal("Riesgo aceptado",row.StatusLabel);
        Assert.Equal("Desvío de Cuenta: cuenta",row.ResultTitle);Assert.Equal("Revisar el desvío y su evidencia.",row.RecommendationLabel);
    }

    [Fact]
    public void UnknownKindsRemainVisibleWithoutInventingAccessCategory()
    {
        var row=CertificationRunFindingPresenter.Project(PresentationCase() with {Status="EstadoNuevo"},"Tipo histórico");
        Assert.Equal("unresolved",row.Category);Assert.Equal("EstadoNuevo",row.StatusLabel);
        Assert.Equal("Elemento faltante: Permiso",row.ResultTitle);
        Assert.Equal(0,CertificationRunFindingPresenter.StatusGroup(row.Deviation.Status));
    }

    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task PagesKeepEveryCaseHistoricalContextAndGlobalFiltersWithoutReadingUnusedItemEvidence()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var setup=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="FINDINGS-PAGE",Name="Desvíos por página"};
        var people=new[]{new Person{EmployeeNumber="F-2",FirstName="Actual 2"},new Person{EmployeeNumber="F-10",FirstName="Actual 10"}};
        var application=new BusinessApplication{Code="APP-F",Name="Aplicación actual"};
        var platform=new TechnicalPlatform{Code="PL-F",Name="Plataforma actual"};
        var role=new TechnicalRole{Code="ROL-F",Name="Rol actual"};
        var permission=new TechnicalPermission{Code="PERM-F",Name="Permiso actual"};
        setup.AddRange(campaign,application,platform);setup.AddRange(people);await setup.SaveChangesAsync();
        var connectionDefinition=new TechnicalConnection{Code="CON-F",Name="Conexión de prueba",TechnicalPlatformId=platform.Id};
        setup.Add(connectionDefinition);await setup.SaveChangesAsync();
        var connector=new Connector{Code="CONNECTOR-F",Name="Conector de prueba",TechnicalConnectionId=connectionDefinition.Id};
        var resource=new TechnicalAccessResource{Code="RESOURCE-F",ExternalReference="Recurso de prueba",TechnicalConnectionId=connectionDefinition.Id};
        setup.AddRange(connector,resource);await setup.SaveChangesAsync();
        role.BusinessApplicationId=application.Id;
        role.MaterializationMode="PlatformEntitlement";role.DefaultTargetScope="RoleOnly";
        role.ConnectorId=connector.Id;role.TechnicalAccessResourceId=resource.Id;
        permission.BusinessApplicationId=application.Id;permission.ConnectorId=connector.Id;permission.TechnicalAccessResourceId=resource.Id;
        setup.AddRange(role,permission);await setup.SaveChangesAsync();
        var account=new Account{Username="cuenta-f",TechnicalPlatformId=platform.Id,PersonId=people[0].Id};
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="FINDINGS-1"};
        var otherRun=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="FINDINGS-OTHER"};
        setup.AddRange(account,run,otherRun);await setup.SaveChangesAsync();
        run.ScopeSnapshotJson=JsonSerializer.Serialize(new{
            personContexts=people.Select(person=>new CertificationPersonContextSnapshot(person.Id,person.PublicId,null,
                "Nombre histórico "+person.EmployeeNumber,person.EmployeeNumber,DateTimeOffset.UtcNow,[],[],[])).ToArray(),
            technicalScopeApplications=new[]{new CertificationHierarchyTechnicalApplication(TechnicalPlatformId:platform.Id,
                TechnicalPlatformCode:"PL-F",TechnicalPlatformName:"Plataforma histórica",BusinessApplicationId:application.Id,
                ApplicationCode:"APP-F",ApplicationName:"Aplicación histórica",ConnectorIds:[connector.PublicId])}
        });
        var kinds=new[]{"TechnicalPermission","PlatformAccount","TechnicalRole","Tipo histórico"};
        var items=Enumerable.Range(0,401).Select(index=>new CertificationItem{
            CertificationCampaignId=campaign.Id,CertificationCampaignRunId=run.Id,SequenceNumber=index+1,
            PersonId=people[index%2].Id,AccountId=account.Id,TechnicalPlatformId=platform.Id,BusinessApplicationId=application.Id,
            TechnicalRoleId=role.Id,TechnicalPermissionId=permission.Id,CanonicalAccessKey="finding-"+index,
            AccessKind=kinds[index%4],AccessCode="ACCESO-"+index,AccessDisplayName="Acceso histórico "+index,
            AccessComparisonResult=index%2==0?"Missing":"Excess"
        }).ToArray();
        var foreignItem=new CertificationItem{CertificationCampaignId=campaign.Id,CertificationCampaignRunId=otherRun.Id,
            SequenceNumber=1,CanonicalAccessKey="foreign-finding"};
        setup.AddRange(items);setup.Add(foreignItem);await setup.SaveChangesAsync();
        var states=new[]{"Open","Closed","InReview","AcceptedRisk"};
        var severities=new[]{"Critical","Alta","None","Medium","Low"};
        var cases=Enumerable.Range(0,401).Select(index=>new AccessDeviation{
            CertificationCampaignId=campaign.Id,CertificationItemId=items[index%items.Length].Id,
            DeviationNumber="FINDING-"+index.ToString("D4"),DeviationType=index%2==0?"MissingRequiredAccess":"UnauthorizedAccess",
            Status=states[index%4],Severity=severities[index%5],RecommendedAction="Investigate",
            Description="Esperado por FormalPositionRole: nombre histórico; DirectAssignment: código intacto. "+new string('x',21_000),
            CreatedAt=new DateTimeOffset(2026,11,1,0,0,0,TimeSpan.Zero).AddSeconds(index)
        }).ToArray();
        setup.AddRange(cases);setup.Add(new AccessDeviation{CertificationItemId=foreignItem.Id,DeviationNumber="FOREIGN-FINDING"});
        await setup.SaveChangesAsync();
        await using var db=fixture.CreateContext();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var original=await service.GetRunAsync(run.PublicId);Assert.NotNull(original);
        var itemKinds=items.ToDictionary(item=>item.PublicId,item=>item.AccessKind);
        var expected=original.AccessDeviations.Select(value=>CertificationRunFindingPresenter.Project(value,itemKinds[value.ItemId])).ToArray();
        Assert.Equal(401,expected.Length);
        // Este cuerpo no participa en la presentación de un caso. La lectura de Ítems completos fallaría por capacidad.
        await db.CertificationItems.Where(item=>item.Id==items[0].Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(item=>item.AccessEvaluationEvidenceJson,new string('x',6_100_000)));
        await db.Database.OpenConnectionAsync();
        var connection=(SqlConnection)db.Database.GetDbConnection();connection.StatisticsEnabled=true;connection.ResetStatistics();
        var first=await service.GetRunFindingsAsync(run.PublicId,new(PageSize:50,Grouping:"none",SortBy:"createdAt",SortDir:"desc"));
        Assert.NotNull(first);Assert.Equal(401,first.Total);Assert.Equal(401,first.UnfilteredTotal);
        var ordered=expected.OrderByDescending(row=>row.Deviation.CreatedAt?.ToUnixTimeMilliseconds()??0)
            .ThenBy(row=>row.Deviation.Id.ToString("D"),StringComparer.Ordinal).ToArray();
        Assert.Equal(ordered.Take(50).Select(row=>row.Deviation.Id),first.Items.Select(row=>row.Deviation.Id));
        foreach(var actual in first.Items)
            Assert.Equal(JsonSerializer.Serialize(expected.Single(row=>row.Deviation.Id==actual.Deviation.Id)),JsonSerializer.Serialize(actual));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<35_000_000,
            "Las ventanas deben leer las descripciones necesarias de los casos, sin repetir el cuerpo ajeno del Ítem.");
        var last=await service.GetRunFindingsAsync(run.PublicId,new(Page:999,PageSize:50,Grouping:"none",SortBy:"createdAt",SortDir:"desc"));
        Assert.Equal(9,last!.Page);Assert.Equal(ordered.Skip(400).Select(row=>row.Deviation.Id),last.Items.Select(row=>row.Deviation.Id));
        var filtered=await service.GetRunFindingsAsync(run.PublicId,new(PageSize:50,Category:"account",Status:"closed",Criticality:"High",
            ApplicationId:application.PublicId,Search:"INVESTIGAR histórico",Grouping:"criticality",SortBy:"createdAt",SortDir:"desc"));
        var matching=expected.Where(row=>row.Category=="account"&&CertificationRunFindingPresenter.StatusGroup(row.Deviation.Status)==2
            &&CertificationRunFindingPresenter.Criticality(row.Deviation.Severity)=="High").ToArray();
        Assert.Equal(matching.Length,filtered!.Total);Assert.Equal(401,filtered.UnfilteredTotal);
        Assert.Equal(matching.Length,filtered.Groups.Sum(group=>group.Count));
        Assert.All(filtered.Items,row=>{Assert.Equal("account",row.Category);Assert.Contains("histórico",row.Deviation.PersonDisplayName);Assert.Equal("Aplicación histórica",row.ApplicationLabel);});
        var personFiltered=await service.GetRunFindingsAsync(run.PublicId,new(PageSize:50,PersonId:people[0].PublicId,Grouping:"person"));
        Assert.NotNull(personFiltered);Assert.NotEmpty(personFiltered.Items);
        Assert.All(personFiltered.Items,row=>Assert.Equal(people[0].PublicId,row.Deviation.PersonPublicId));
        Assert.Single(personFiltered.Groups);Assert.Equal(people[0].PublicId.ToString("D"),personFiltered.Groups[0].Key);
        var none=await service.GetRunFindingsAsync(run.PublicId,new(Search:"No existe esta coincidencia"));
        Assert.Equal(0,none!.Total);Assert.Empty(none.Items);
        Assert.Null(await service.GetRunFindingsAsync(Guid.NewGuid(),new()));
        await Assert.ThrowsAsync<ArgumentException>(()=>service.GetRunFindingsAsync(run.PublicId,new(Category:"cualquier valor")));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.GetRunFindingsAsync(run.PublicId,new(),cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
