using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportDefinitionLookupSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TemplateLookupFiltersBeforeReadingBodiesAndKeepsDeletedOverridesAndRequestLimits()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext())
        {
            seed.ReportDefinitions.AddRange(Enumerable.Range(0, 200).Select(index => new ReportDefinition
            {
                Code = $"OTRO-{index:D4}", Name = $"Otro {index:D4}", QueryType = "AUD_LOGIN",
                Description = index == 0 ? new string('x', 6_100_000) : "No solicitado"
            }));
            seed.ReportDefinitions.AddRange(
                new ReportDefinition { Code = "AUD_LOGIN", Name = "Ingresos", IsActive = false },
                new ReportDefinition { Code = "APPROVAL_HISTORY", Name = "Aprobaciones", IsDeleted = true });
            await seed.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            await db.Database.OpenConnectionAsync();
            var connection = (SqlConnection)db.Database.GetDbConnection();
            connection.StatisticsEnabled = true;
            connection.ResetStatistics();
            var service = new ReportService(db);
            var rows = await service.GetDefinitionsAsync([" aud_login ", "APPROVAL_HISTORY", "AUD_LOGIN", "NO_EXISTE"]);
            Assert.Equal(new[] { "Aprobaciones", "Ingresos" }, rows.Select(row => row.Name));
            Assert.True(rows[0].IsDeleted);
            Assert.False(rows[1].IsActive);
            Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
                "La consulta no debe transferir el cuerpo de una definición ajena a las plantillas solicitadas.");
            Assert.Empty(db.ChangeTracker.Entries());
            Assert.Empty(await service.GetDefinitionsAsync(["NO_EXISTE"]));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetDefinitionsAsync(
                ["AUD_LOGIN"], new CancellationToken(canceled: true)));
        }

        await fixture.StartAsync<ReportsController>(services => new ReportsController(null!,
            new ReportService(services.GetRequiredService<SataxisDbContext>()), null!));
        fixture.SetRole("SUPER_ADMIN");
        using var missing = await fixture.Client.GetAsync("/api/reports/definitions");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var tooMany = await fixture.Client.GetAsync("/api/reports/definitions?" + string.Join('&',
            Enumerable.Range(0, 101).Select(index => $"codes=R-{index}")));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        using var tooLong = await fixture.Client.GetAsync("/api/reports/definitions?codes=" + new string('x', 451));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var response = await fixture.Client.GetFromJsonAsync<ReportDefinitionResponse[]>(
            "/api/reports/definitions?codes=AUD_LOGIN&codes=APPROVAL_HISTORY");
        Assert.Equal(2, response!.Length);
        Assert.True(Assert.Single(response, row => row.Code == "APPROVAL_HISTORY").IsDeleted);
    }
}
