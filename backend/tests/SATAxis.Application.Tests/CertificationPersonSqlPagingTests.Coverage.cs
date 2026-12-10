using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonSqlPagingTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CoverageSqlPagesKeepHistoricalPopulationEmptyPlatformsAndCanonicalWeightedMetrics()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "COBERTURA-SQL", Name = "Cobertura SQL" };
        var platforms = Enumerable.Range(0, 3).Select(index => new TechnicalPlatform
            { Code = $"COB-{index}", Name = $"Catálogo actual {index}" }).ToArray();
        var application = new BusinessApplication { Code = "COB-APP", Name = "Aplicación actual" };
        var people = Enumerable.Range(0, 9).Select(index => new Person
            { EmployeeNumber = $"COB-{index}", FirstName = "Persona", LastName = index.ToString() }).ToArray();
        db.Add(campaign); db.Add(application); db.AddRange(platforms); db.AddRange(people);
        await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "COB-SQL-1",
            StartedAt = DateTimeOffset.UtcNow, Status = CertificationCampaignRunStatuses.PendingVerification };
        db.Add(run); await db.SaveChangesAsync();
        var contexts = people.Select((person, index) => new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
            $"Histórica {index}", person.EmployeeNumber, run.StartedAt,
            index == 8 ? [] : [new(index + 1, true, index + 1, "P", "Posición", [new(index % 3 + 1, "U", $"Área histórica {index % 3}")])], [], [])).ToArray();
        var connector = Guid.NewGuid();
        CertificationHierarchyTechnicalApplication[] scope = [
            new(platforms[0].Id, "H-A", "Ámbito Alfa", application.Id, "APP", "Histórica", [connector]),
            new(platforms[1].Id, "H-B", "", application.Id, "APP", "Histórica", []),
            new(platforms[1].Id, "H-B", "Etiqueta posterior", application.Id, "APP", "Histórica", []),
            new(platforms[2].Id, "H-C", "Sin ítems", application.Id, "APP", "Histórica", [])];
        run.ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = contexts, technicalScopeApplications = scope });
        var sequence = 0;
        for (var person = 0; person < people.Length - 1; person++)
        {
            foreach (var comparison in new[] { "Compliant", person % 2 == 0 ? "Missing" : "NotEvaluable" })
                db.Add(new CertificationItem
                {
                    CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = ++sequence,
                    CanonicalAccessKey = $"coverage-{sequence}", PersonId = people[person].Id,
                    TechnicalPlatformId = platforms[person % 2].Id, AccessKind = CertificationAccessKinds.TechnicalPermission,
                    AccessComparisonResult = comparison, AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
                    { evaluationReasonCode = comparison == "NotEvaluable" ? "MissingRecipientAccount" : "", unused = "" })
                });
        }
        db.AddRange(
            new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = ++sequence, CanonicalAccessKey = $"AccountDiscovery|x|{connector}|x", BusinessApplicationId = application.Id,
                PersonId = people[0].Id, AccessKind = CertificationAccessKinds.AccountDiscovery, AccessComparisonResult = "NotEvaluable" },
            new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = ++sequence, CanonicalAccessKey = "coverage-account", PersonId = people[0].Id,
                TechnicalPlatformId = platforms[0].Id, AccessKind = CertificationAccessKinds.PlatformAccount, AccessComparisonResult = "Excess" },
            new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = ++sequence, CanonicalAccessKey = "coverage-unattributed", AccessKind = CertificationAccessKinds.TechnicalRole,
                AccessComparisonResult = "NotEvaluable" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = Service(db, new Actor(null, [SysRoleCodes.SuperAdministrator]));
        var legacy = await service.GetRunAsync(run.PublicId);
        Assert.NotNull(legacy);
        Assert.NotNull(legacy.Coverage);
        // La referencia canónica es pequeña. La evidencia pesada se agrega después:
        // la ruta completa tiene un límite de capacidad y no es el lector bajo prueba.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE sataxis.CertificationItem SET AccessEvaluationEvidenceJson=
                JSON_MODIFY(AccessEvaluationEvidenceJson,'$.unused',REPLICATE(CAST(N'x' AS nvarchar(max)),6100000))
            WHERE CertificationCampaignRunId={run.Id} AND SequenceNumber=1;
            """);
        // El proyector de cobertura deduplica capturas. Probar esa regla sin depender
        // del proyector legacy de incidencias, que requiere Personas únicas.
        var storedRun = await db.CertificationCampaignRuns.SingleAsync(value => value.Id == run.Id);
        storedRun.ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = contexts.Concat(
            [contexts[0] with { PersonName = "Duplicada", FormalAssignments = [] }]), technicalScopeApplications = scope });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true;
        foreach (var dimension in new[] { "platform", "organization" })
        {
            var expected = dimension == "platform" ? legacy.Coverage.Platforms : legacy.Coverage.OrganizationUnits;
            connection.ResetStatistics();
            var actual = await service.GetRunCoverageAsync(run.PublicId, new(dimension, PageSize: 100));
            Assert.NotNull(actual);
            Assert.Equal(expected.Count, actual.Total);
            Assert.Equal(JsonSerializer.Serialize(expected.OrderBy(row => row.Id)),
                JsonSerializer.Serialize(actual.Items.OrderBy(row => row.Id)));
            Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
                "Cobertura no debe transferir los cuerpos completos de la evidencia.");
            var first = await service.GetRunCoverageAsync(run.PublicId, new(dimension, PageSize: 2));
            var last = await service.GetRunCoverageAsync(run.PublicId, new(dimension, Page: 999, PageSize: 2));
            Assert.Equal(actual.Items.Take(2), first!.Items);
            Assert.Equal(actual.Items.Skip((last!.Page - 1) * 2), last.Items);
            var empty = await service.GetRunCoverageAsync(run.PublicId, new(dimension, Page: 999, Search: "inexistente"));
            Assert.Equal(0, empty!.Total); Assert.Equal(expected.Count, empty.UnfilteredTotal);
            Assert.Equal(1, empty.Page); Assert.Empty(empty.Items);
        }
        var searched = await service.GetRunCoverageAsync(run.PublicId, new(Search: "ambito"));
        Assert.Single(searched!.Items); Assert.Equal("Ámbito Alfa", searched.Items[0].Label);
        Assert.Null(await Service(db, new Actor(Guid.NewGuid(), [])).GetRunCoverageAsync(run.PublicId, new()));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GetRunCoverageAsync(run.PublicId, new(Dimension: "otra")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetRunCoverageAsync(run.PublicId, new(), new CancellationToken(true)));
    }
}
