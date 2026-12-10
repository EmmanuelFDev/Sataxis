using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonSqlPagingTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TimelinePagesKeepCanonicalOrderAndCompanyScopeWithoutReadingOtherBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "EVENTS", Name = "Empresa de eventos" };
        var foreignCompany = new Company { Code = "EVENTS-OTHER", Name = "Empresa ajena" };
        var campaign = new CertificationCampaign { Code = "EVENTS", Name = "Campaña de eventos" };
        db.AddRange(company, foreignCompany, campaign);
        await db.SaveChangesAsync();
        campaign.CompanyId = company.Id;
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EVENTS-1" };
        var emptyRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EVENTS-2" };
        var owner = new Person { EmployeeNumber = "EVENTS-READER", FirstName = "Lector", CompanyId = company.Id };
        var foreignPerson = new Person { EmployeeNumber = "EVENTS-FOREIGN", FirstName = "Ajeno", CompanyId = foreignCompany.Id };
        db.AddRange(run, emptyRun, owner, foreignPerson);
        await db.SaveChangesAsync();
        var reader = new SysUser { Username = "events-reader", Email = "lector@events.example.test", PersonId = owner.Id, IsActive = true };
        var foreignReader = new SysUser { Username = "events-foreign", Email = "ajeno@events.example.test", PersonId = foreignPerson.Id, IsActive = true };
        var at = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var events = Enumerable.Range(0, 202).Select(index => new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            OccurredAt = at.AddSeconds(index / 3), Stage = index % 2 == 0 ? "Queued" : "EvaluationCompleted",
            Message = index == 0 ? new string('x', 6_100_000) : $"Evento histórico {index:D3}",
            DetailsJson = index == 100 ? JsonSerializer.Serialize(new { unused = new string('x', 3_000_000) }) : "{}"
        }).ToArray();
        run.ScopeSnapshotJson = JsonSerializer.Serialize(new { unused = new string('x', 5_100_000) });
        db.AddRange(reader, foreignReader);
        db.AddRange(events);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Service(db, new Actor(null, [SysRoleCodes.SuperAdministrator]));
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true;
        connection.ResetStatistics();
        var page = await service.GetRunEventsAsync(run.PublicId, 2, 100);
        Assert.NotNull(page);
        Assert.Equal(202, page.Total);
        Assert.Equal(2, page.Page);
        Assert.Equal(100, page.Items.Count);
        Assert.Equal(events.OrderBy(item => item.OccurredAt).ThenBy(item => item.Id).Skip(100).Take(100)
            .Select(item => item.Message), page.Items.Select(item => item.Message));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "La página no debe transferir metadatos de la ejecución, DetailsJson ni mensajes de otras páginas.");
        var last = await service.GetRunEventsAsync(run.PublicId, int.MaxValue, int.MaxValue);
        Assert.Equal(3, last!.Page);
        Assert.Equal(100, last.PageSize);
        Assert.Equal(2, last.Items.Count);
        var empty = await service.GetRunEventsAsync(emptyRun.PublicId, 99, 100);
        Assert.Equal(1, empty!.Page);
        Assert.Empty(empty.Items);
        Assert.Null(await service.GetRunEventsAsync(Guid.NewGuid()));
        Assert.Null(await Service(db, new Actor(Guid.NewGuid(), [])).GetRunEventsAsync(run.PublicId));
        Assert.Null(await Service(db, new Actor(foreignReader.PublicId, [])).GetRunEventsAsync(run.PublicId));
        Assert.Equal(100, (await Service(db, new Actor(reader.PublicId, []))
            .GetRunEventsAsync(run.PublicId, 2, 100))!.Items.Count);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetRunEventsAsync(run.PublicId, 2, 100, cancelled.Token));

        await db.CertificationCampaignEvents.Where(item => item.Id == events[0].Id)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Message, "Evento histórico 000"));
        await db.CertificationCampaignRuns.Where(item => item.Id == run.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ScopeSnapshotJson, "{\"executionMode\":\"ScheduleOnce\"}"));
        var canonical = await service.GetRunAsync(run.PublicId);
        Assert.Equal(JsonSerializer.Serialize(canonical!.EventDetails!.Skip(100).Take(100)), JsonSerializer.Serialize(page.Items));
        var originalLive=await service.GetRunLiveAsync(run.PublicId);
        await db.CertificationCampaignEvents.Where(item=>item.Id==events[0].Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(item=>item.Message,new string('x',6_100_000)));
        var wideScope=JsonSerializer.Serialize(new {executionMode="ScheduleOnce",unused=new string('x',5_100_000),
            PERSONCONTEXTS=new[]{new { PersonId=1,Name=new string('h',1_000_000) }}});
        await db.CertificationCampaignRuns.Where(item=>item.Id==run.Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(item=>item.ScopeSnapshotJson,wideScope));
        await db.CertificationCampaigns.Where(item=>item.Id==campaign.Id)
            .ExecuteUpdateAsync(set=>set.SetProperty(item=>item.LastExecutionSummaryJson,new string('x',6_100_000)));
        var currentVersion=Convert.ToBase64String(await db.CertificationCampaignRuns.Where(item=>item.Id==run.Id)
            .Select(item=>item.RowVersion).SingleAsync());
        Assert.NotEqual(originalLive!.Run.RowVersion,currentVersion);
        var expectedRun=originalLive.Run with {RowVersion=currentVersion};
        connection.ResetStatistics();
        var progress=await service.GetRunProgressAsync(run.PublicId);
        Assert.NotNull(progress);
        Assert.Equal("ScheduleOnce",progress.Run.ExecutionMode);
        Assert.Equal(JsonSerializer.Serialize(expectedRun),JsonSerializer.Serialize(progress.Run));
        Assert.Equal(originalLive.Progress,progress.Progress);
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"])<1_000_000,
            "El progreso sólo lee el modo del alcance; no descarga el cuerpo histórico ni los mensajes ni el resumen completo de la Campaña.");
        var progressShape=JsonSerializer.SerializeToElement(progress);
        foreach(var field in new[]{"Events","EventDetails","CampaignScope","Evaluations"})
            Assert.False(progressShape.TryGetProperty(field,out _),$"El progreso no debe transportar {field}.");
        Assert.Null(await Service(db,new Actor(foreignReader.PublicId,[])).GetRunProgressAsync(run.PublicId));
        Assert.Null(await service.GetRunProgressAsync(Guid.NewGuid()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.GetRunProgressAsync(run.PublicId,cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
