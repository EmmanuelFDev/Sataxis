using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationHierarchyNodePagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ParentHashKeysIgnoreCaseAndPreserveTheRequestedKeyInTheResponse()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var campaign=new CertificationCampaign{Code="HIER-CASE",Name="Mayúsculas"};
        var platform=new TechnicalPlatform{Code="HIER-CASE-PL",Name="Plataforma"};
        var application=new BusinessApplication{Code="HIER-CASE-APP",Name="Aplicación"};
        db.AddRange(campaign,platform,application);await db.SaveChangesAsync();
        var scope=new[]{new CertificationHierarchyTechnicalApplication(platform.Id,platform.Code,platform.Name,
            application.Id,application.Code,application.Name,[])};
        var run=new CertificationCampaignRun{CertificationCampaignId=campaign.Id,RunNumber="HIER-CASE-1",
            ScopeSnapshotJson=JsonSerializer.Serialize(new{technicalScopeApplications=scope,personContexts=Array.Empty<CertificationPersonContextSnapshot>()})};
        db.Add(run);await db.SaveChangesAsync();db.ChangeTracker.Clear();
        var service=new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var root=Assert.Single((await service.GetHierarchyAsync(run.PublicId,new()))!.Items);
        var uppercase=root.Key.ToUpperInvariant();
        var page=await service.GetHierarchyAsync(run.PublicId,new(uppercase));
        Assert.True(page!.ParentFound);Assert.Equal(uppercase,page.ParentKey);
        var app=Assert.Single(page.Items);Assert.Equal(application.Code,app.Code);
        var leaf=await service.GetHierarchyAsync(run.PublicId,new(app.Key.ToUpperInvariant()));
        Assert.True(leaf!.ParentFound);Assert.Empty(leaf.Items);Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task NodesMatchHistoricalTreeAcrossBranchesPagesAndSharedDiscoveriesWithoutReadingWideEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "HIER-SQL", Name = "Jerarquía SQL" };
        var platform = new TechnicalPlatform { Code = "HIER-PL", Name = "Plataforma actual" };
        var app = new BusinessApplication { Code = "HIER-A", Name = "Aplicación actual" };
        var app2 = new BusinessApplication { Code = "HIER-B", Name = "Segunda actual" };
        var empty = new BusinessApplication { Code = "HIER-EMPTY", Name = "Sin accesos" };
        var people = Enumerable.Range(0, 205).Select(index => new Person
            { EmployeeNumber = "H-" + index, FirstName = "Persona " + index }).ToArray();
        setup.AddRange(campaign, platform, app, app2, empty); setup.AddRange(people); await setup.SaveChangesAsync();
        var account = new Account { Username = "Cuenta Á", TechnicalPlatformId = platform.Id };
        setup.Add(account); await setup.SaveChangesAsync();
        var connector = Guid.NewGuid();
        var scope = new[]
        {
            new CertificationHierarchyTechnicalApplication(platform.Id, platform.Code, "Plataforma histórica", app.Id, app.Code, "Aplicación histórica", [connector]),
            new CertificationHierarchyTechnicalApplication(platform.Id, platform.Code, "Nombre posterior", app2.Id, app2.Code, "Segunda histórica", [connector]),
            new CertificationHierarchyTechnicalApplication(platform.Id, platform.Code, "Nombre posterior", empty.Id, empty.Code, "Sin accesos", [])
        };
        var contexts = people.Select((person,index) => new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
            "Nombre histórico " + (index % 2 == 0 ? "Á " : "a ") + index, person.EmployeeNumber, DateTimeOffset.UtcNow,
            [new CertificationFormalAssignmentContext(index+1,true,900,"POS","Puesto histórico",
                [new CertificationOrganizationUnitSegment(800,"U","Unidad histórica")])],
            [new CertificationLaborRoleContext(700,"ROL","Rol histórico",
                [new CertificationLaborRoleOrigin(CertificationLaborRoleOriginTypes.Position,900,"Puesto histórico")]),
             new CertificationLaborRoleContext(701,"ADD","Rol adicional",
                [new CertificationLaborRoleOrigin(CertificationLaborRoleOriginTypes.Additional,701,"Asignación directa")])], [])).ToArray();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "HIER-1",
            ScopeSnapshotJson = JsonSerializer.Serialize(new { technicalScopeApplications = scope, personContexts = contexts }) };
        setup.Add(run); await setup.SaveChangesAsync();
        var results = new[] { "Compliant", "Missing", "NotEvaluable", "NotApplicable", "Excess" };
        var items = Enumerable.Range(0, 1101).Select(index => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = index + 1,
            PersonId = people[index % 200].Id, AccountId = account.Id, TechnicalPlatformId = platform.Id,
            BusinessApplicationId = index % 3 == 0 ? app2.Id : app.Id,
            CanonicalAccessKey = "hier-access-" + index, AccessCode = "H-" + index,
            AccessDisplayName = "Acceso " + index, AccessComparisonResult = results[index % results.Length]
        }).ToList();
        // La causa esperada y el descubrimiento quedan en ventanas distintas.
        items[0].BusinessApplicationId = app.Id; items[0].IsExpectedAccess = true;
        items[0].AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable;
        items[0].AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
        {
            evaluationReasonCode = CertificationEvaluationReasonCodes.MissingRecipientAccount,
            recipientResolution = new CertificationRecipientResolutionSnapshot("Resolved","",app.PublicId,app.Code,app.Name,
                connector,"CON","Conector",1,account.PublicId,account.Username,"NotFound","","","scope")
        });
        items.Add(new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 1200, PersonId = people[0].Id, TechnicalPlatformId = platform.Id,
            AccessKind = CertificationAccessKinds.AccountDiscovery, AccessCode = "DISCOVERY_" + connector.ToString("N"),
            CanonicalAccessKey = "shared-discovery", AccessComparisonResult = CertificationAccessComparisonResults.NotEvaluable });
        items.Add(new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 1201, AccountId = account.Id, TechnicalPlatformId = platform.Id, BusinessApplicationId = app.Id,
            CanonicalAccessKey = "without-person", AccessComparisonResult = CertificationAccessComparisonResults.Excess });
        setup.AddRange(items); await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db,null!,null!,null!,null!,PartialUpdateSqlFixture.CurrentUser());
        var original = await service.GetRunAsync(run.PublicId); Assert.NotNull(original);
        var expectedPeople = original.PersonResults!;
        CertificationHierarchyNodePage Expected(CertificationHierarchyQuery query) => CertificationHierarchyProjection.BuildNodePage(
            run.PublicId,query,original.Evaluations,expectedPeople,scope,original.EvidenceSources ?? []);
        var rootExpected = Expected(new());
        var platformNode = Assert.Single(rootExpected.Items);
        Assert.Equal(205, platformNode.Statistics.People);
        var appNode = Expected(new(platformNode.Key)).Items.Single(node => node.Code == app.Code);
        var unit = Expected(new(appNode.Key)).Items.Single(node => node.Code == "U");
        var position = Assert.Single(Expected(new(unit.Key)).Items);
        var role = Assert.Single(Expected(new(position.Key)).Items);
        var firstPeople = Expected(new(role.Key,1,100));
        var personNode = firstPeople.Items[0];
        // El índice del árbol no debe leer estos cuerpos ajenos a sus estadísticas.
        var wide = new string('x',6_100_000);
        await db.CertificationItems.Where(item => item.Id == items[1].Id).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.ExpectedAccessSourcesJson,wide).SetProperty(item => item.EffectiveCapabilitiesSnapshotJson,wide));
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var queries = new[] { new CertificationHierarchyQuery(),new(platformNode.Key),new(appNode.Key),
            new(unit.Key,ApplicationKey:appNode.Key),new(position.Key,ApplicationKey:appNode.Key),
            new(role.Key,1,100,appNode.Key),new(role.Key,999,100,appNode.Key),new(personNode.Key,ApplicationKey:appNode.Key) };
        foreach (var query in queries)
        {
            var actual = await service.GetHierarchyAsync(run.PublicId,query);
            Assert.Equal(JsonSerializer.Serialize(Expected(query)),JsonSerializer.Serialize(actual));
        }
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 12_000_000,
            "Las páginas del árbol no deben descargar evidencia ni capacidades de todos los Ítems.");
        var noHint = new CertificationHierarchyQuery(unit.Key);
        Assert.Equal(JsonSerializer.Serialize(Expected(noHint)),JsonSerializer.Serialize(await service.GetHierarchyAsync(run.PublicId,noHint)));
        var wrongHint = await service.GetHierarchyAsync(run.PublicId,new(unit.Key,ApplicationKey:new string('0',64)));
        Assert.False(wrongHint!.ParentFound);
        Assert.False((await service.GetHierarchyAsync(run.PublicId,new("inexistente")))!.ParentFound);
        foreach(var (search,searchPage) in new[]{("H-0",1),("historico",999),("Cuenta a",1),("0 Nombre",1),("sin coincidencias",1)})
        {
            var expectedSearch=CertificationHierarchyProjection.SearchPersonRoutes(run.PublicId,search,searchPage,50,
                original.Evaluations,expectedPeople,scope,original.EvidenceSources??[]);
            var actualSearch=await service.SearchHierarchyPersonRoutesAsync(run.PublicId,search,searchPage,50);
            Assert.Equal(JsonSerializer.Serialize(expectedSearch),JsonSerializer.Serialize(actualSearch));
        }
        Assert.Empty((await service.SearchHierarchyPersonRoutesAsync(run.PublicId,"  "))!.Items);
        Assert.Null(await service.SearchHierarchyPersonRoutesAsync(Guid.NewGuid(),"Nombre"));
        Assert.Null(await service.GetHierarchyAsync(Guid.NewGuid(),new()));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetHierarchyAsync(run.PublicId,new(),cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
