using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonSqlPagingTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ExactItemPreservesCanonicalHistoryAndScopeWithoutReadingOtherItemBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "ITEM", Name = "Empresa del ítem" };
        var otherCompany = new Company { Code = "ITEM-OTHER", Name = "Otra Empresa" };
        var person = new Person { EmployeeNumber = "ACTUAL", FirstName = "Nombre", LastName = "Actual" };
        var campaign = new CertificationCampaign { Code = "ITEM", Name = "Campaña del ítem" };
        db.AddRange(company, otherCompany, person, campaign); await db.SaveChangesAsync();
        person.CompanyId = company.Id; campaign.CompanyId = company.Id;
        var at = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ITEM-1",
            StartedAt = at, Status = CertificationCampaignRunStatuses.PendingVerification };
        var otherRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ITEM-2",
            StartedAt = at, Status = CertificationCampaignRunStatuses.PendingVerification };
        db.AddRange(run, otherRun); await db.SaveChangesAsync();
        var context = new CertificationPersonContextSnapshot(person.Id, person.PublicId, company.Id,
            "Persona histórica", "HIST-001", at, [new(1, true, 1, "POS", "Posición histórica",
                [new(1, "UNI", "Unidad histórica")])], [], []);
        run.ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = new[] { context } });
        var otherPerson = new Person { EmployeeNumber = "OTRA", FirstName = "Persona", LastName = "Externa", CompanyId = otherCompany.Id };
        db.Add(otherPerson); await db.SaveChangesAsync();
        var reader = new SysUser { Username = "item-lector", Email = "lector@item.example.test", PersonId = person.Id, IsActive = true };
        var otherReader = new SysUser { Username = "item-externo", Email = "externo@item.example.test", PersonId = otherPerson.Id, IsActive = true };
        db.AddRange(reader, otherReader);
        var selected = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            PersonId = person.Id, SequenceNumber = 1, CanonicalAccessKey = "item:1",
            AccessKind = CertificationAccessKinds.TechnicalPermission, AccessCode = "PERM", AccessDisplayName = "Permiso histórico",
            AccessComparisonResult = CertificationAccessComparisonResults.Compliant };
        var wide = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            PersonId = person.Id, SequenceNumber = 2, CanonicalAccessKey = "item:2",
            AccessKind = CertificationAccessKinds.TechnicalPermission, AccessComparisonResult = "Missing",
            AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new { unused = new string('x', 6_100_000) }) };
        var foreign = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = otherRun.Id,
            SequenceNumber = 1, CanonicalAccessKey = "other:1", AccessKind = CertificationAccessKinds.TechnicalPermission };
        db.AddRange(selected, wide, foreign); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = Service(db, new Actor(null, [SysRoleCodes.SuperAdministrator]));
        await db.Database.OpenConnectionAsync();
        var sql = (SqlConnection)db.Database.GetDbConnection(); sql.StatisticsEnabled = true; sql.ResetStatistics();
        var actual = await service.GetRunItemAsync(run.PublicId, selected.PublicId);
        Assert.NotNull(actual);
        Assert.Equal("Persona histórica", actual.PersonName);
        Assert.Equal("HIST-001", actual.EmployeeNumber);
        Assert.Equal("Unidad histórica", actual.OrganizationUnitName);
        Assert.True(Assert.IsType<long>(sql.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "Consultar un ítem no debe transferir el cuerpo de otra evaluación, aunque pertenezca a la misma Persona.");
        Assert.Null(await service.GetRunItemAsync(run.PublicId, foreign.PublicId));
        Assert.Null(await service.GetRunItemAsync(run.PublicId, Guid.NewGuid()));
        Assert.Null(await service.GetRunItemAsync(Guid.NewGuid(), selected.PublicId));
        Assert.Null(await Service(db, new Actor(Guid.NewGuid(), [])).GetRunItemAsync(run.PublicId, selected.PublicId));
        Assert.Null(await Service(db, new Actor(otherReader.PublicId, [])).GetRunItemAsync(run.PublicId, selected.PublicId));
        Assert.Equal("Persona histórica", (await Service(db, new Actor(reader.PublicId, []))
            .GetRunItemAsync(run.PublicId, selected.PublicId))!.PersonName);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetRunItemAsync(run.PublicId, selected.PublicId, cancelled.Token));

        // El oráculo completo se usa sólo después de quitar el cuerpo grande;
        // la comprobación anterior ya acreditó que la consulta puntual no lo leyó.
        await db.CertificationItems.Where(row => row.Id == wide.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.AccessEvaluationEvidenceJson, "{}"));
        var legacy = await service.GetRunAsync(run.PublicId);
        Assert.Equal(JsonSerializer.Serialize(legacy!.Evaluations.Single(row => row.CertificationItemId == selected.PublicId)),
            JsonSerializer.Serialize(actual));
        await db.Persons.Where(row => row.Id == person.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.IsDeleted, true));
        var deletedPerson = await service.GetRunItemAsync(run.PublicId, selected.PublicId);
        Assert.Equal("Persona histórica", deletedPerson!.PersonName);
        Assert.Equal("HIST-001", deletedPerson.EmployeeNumber);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
