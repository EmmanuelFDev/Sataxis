using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgileEnterpriseQueueTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AgileTribe")]
    [InlineData("AgileSquad")]
    [InlineData("AgileChapter")]
    [InlineData("AgileGuild")]
    public async Task AgileStructureQueueAcceptsTheTaskContractReturnedByPreparation(string entityType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var people = Enumerable.Range(1, 6).Select(i => new Person { EmployeeNumber = "COLA-" + i, FirstName = "Persona", LastName = i.ToString() }).ToArray();
        var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso de prueba" };
        db.AddRange(people); db.Add(process); await db.SaveChangesAsync();
        var tribe = new AgileTribe { Code = "TRIBE", Name = "Tribe", TribeOwnerPersonId = people[0].Id,
            StartDate = DateTimeOffset.UtcNow.AddYears(-1), EndDate = DateTimeOffset.UtcNow.AddYears(2) };
        var chapter = new AgileChapter { Code = "CHAPTER", Name = "Chapter", ChapterLeadPersonId = people[3].Id };
        var guild = new AgileGuild { Code = "GUILD", Name = "Guild", CommunityLeadPersonId = people[4].Id };
        db.AddRange(tribe, chapter, guild); await db.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SQUAD", Name = "Squad", Objective = "Objetivo", TribeId = tribe.Id,
            ProductOwnerPersonId = people[1].Id, TechnicalLeadPersonId = people[2].Id, FunctionalOwnerPersonId = people[5].Id,
            StartDate = tribe.StartDate, EndDate = tribe.EndDate };
        db.Add(squad); db.Add(new AgileTribeBusinessProcess { AgileTribeId = tribe.Id, BusinessProcessId = process.Id });
        await db.SaveChangesAsync();
        var publicId = entityType switch { "AgileTribe" => tribe.PublicId, "AgileSquad" => squad.PublicId,
            "AgileChapter" => chapter.PublicId, _ => guild.PublicId };
        var kind = entityType["Agile".Length..];
        var audit = PartialUpdateSqlFixture.Audit(db);
        var service = new AgileEnterpriseService(db,
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit), audit);
        var before = (await service.GetStructureAsync(kind, publicId))!;
        var result = await service.SaveStructureAsync(kind, publicId,
            AgileStructureUpdateContract.FromModel(before) with { Name = "Cambio solicitado", Reason = "Contrato de tarea real" });
        var operation = Assert.Single(result.GovernedOperations);
        await using var verify = fixture.CreateContext();
        var queue = Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.True(queue.Id > 0);
        Assert.Equal(queue.PublicId, operation.TaskId);
        Assert.Equal(entityType, queue.EntityType);
        Assert.Equal(before.InternalId, queue.EntityId);
        Assert.Equal(ExecutionQueueTypes.AgileStructureModelApplication, queue.JobType);
        Assert.Equal(ExecutionOperationTypes.UpdateAttributes, queue.OperationType);
        var snapshot = Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(queue.Id, snapshot.ExecutionQueueItemId);
        Assert.Contains("Cambio solicitado", snapshot.AfterJson);
        Assert.Equal(before.Name, result.Name);
        Assert.Equal(before.RowVersion, result.RowVersion);
        var requestAudit = Assert.Single(await verify.AuditLogs
            .Where(item => item.Action == "RequestAgileModelChange" && item.TargetEntityPublicId == queue.PublicId)
            .ToArrayAsync());
        Assert.Equal("Contrato de tarea real", requestAudit.Justification);
        using var context = JsonDocument.Parse(requestAudit.OperationReasonContextJson);
        Assert.Equal("Unknown", context.RootElement.GetProperty("origin").GetString());
    }
}
