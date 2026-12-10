using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorRunLogPagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task BothLogRoutesKeepSqlFiltersStablePagesAndPublicRunIdentifiers()
    {
        await using var fixture = new PartialUpdateSqlFixture { ApplyPublicIdentifierResponseFilter = true };
        await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "LOG", Name = "Plataforma sintética" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "LOG", Name = "Conexión sintética", Type = "SqlServer",
            TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "LOG", Name = "Conector sintético", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var runs = Enumerable.Range(1, 2).Select(i => new ConnectorRun { ConnectorId = connector.Id,
            TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id, RunNumber = $"LOG-{i}",
            Status = ConnectorRunStatuses.Failed }).ToArray();
        db.AddRange(runs); await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var logs = Enumerable.Range(1, 137).Select(i => new ConnectorRunLog { ConnectorRunId = runs[0].Id,
            Timestamp = instant.AddSeconds(i / 7), Level = i % 2 == 0 ? "Error" : "Information",
            Message = i % 3 == 0 ? $"encontrar-{i}" : $"otro-{i}",
            DetailsJson = JsonSerializer.Serialize(new { registro = i, texto = $"Detalle {i}" }) }).ToArray();
        db.AddRange(logs);
        db.Add(new ConnectorRunLog { ConnectorRunId = runs[0].Id, IsDeleted = true, Level = "Error", Message = "encontrar retirado" });
        db.Add(new ConnectorRunLog { ConnectorRunId = runs[1].Id, Level = "Error", Message = "encontrar otra ejecución" });
        var diagnosticJson = JsonSerializer.Serialize(new { id = "diagnostico-tardio", occurredAt = instant.ToString("O"),
            correlationId = "sintetica", context = new { provider = "SQL Server", operation = "Leer", phase = "Conexión",
                runId = runs[1].PublicId.ToString(), rfcName = "RFC_SINTETICA", internalId = 999 },
            causes = new[] { new { type = "SqlException", message = "Causa sintética", nativeCode = "18456" } },
            trace = "Traza sintética", internalId = 999 });
        db.AddRange(Enumerable.Range(1, 1000).Select(i => new ConnectorRunLog { ConnectorRunId = runs[1].Id,
            Timestamp = instant.AddMilliseconds(i / 7), Level = "Error", Message = $"Diagnóstico {i}",
            DetailsJson = i == 501 ? diagnosticJson : i > 501 ? diagnosticJson.Replace("diagnostico-tardio", "otro-diagnostico")
                : i == 1 ? "JSON inválido" : "{}" }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ConnectorService(db, null!);
        var management = new ConnectorManagementQueryService(new EfApplicationDataSession(db));
        foreach (var descending in new[] { false, true })
        {
            var expected = descending ? logs.OrderByDescending(log => log.Timestamp).ThenByDescending(log => log.Id)
                : logs.OrderBy(log => log.Timestamp).ThenBy(log => log.Id);
            var request = new ConnectorRunLogQuery { PageSize = 100, SortDir = descending ? "desc" : "asc" };
            var first = await service.GetLogsAsync(runs[0].PublicId, request);
            var last = await service.GetLogsAsync(runs[0].PublicId, request with { Page = 2 });
            Assert.Equal(137, first.Total); Assert.Equal(137, last.Total);
            Assert.Equal(100, first.Items.Count); Assert.Equal(37, last.Items.Count);
            Assert.Equal(expected.Select(log => log.Id), first.Items.Concat(last.Items).Select(log => log.Id));
            Assert.Equal(expected.Select(log => new { log.Timestamp, log.Level, log.Message, log.DetailsJson }),
                first.Items.Concat(last.Items).Select(log => new { log.Timestamp, log.Level, log.Message, log.DetailsJson }));
            var secondRoute = await management.GetRunLogsAsync(runs[0].PublicId, request with { Page = 2 });
            Assert.Equal(OperationStatus.Success, secondRoute.Status);
            Assert.Equal(last.Items.Select(log => log.Id), secondRoute.Value!.Items.Select(log => log.Id));
            var beyond = await service.GetLogsAsync(runs[0].PublicId, request with { Page = 9999 });
            Assert.Equal(2, beyond.Page); Assert.Equal(last.Items.Select(log => log.Id), beyond.Items.Select(log => log.Id));
        }
        var filtered = await service.GetLogsAsync(runs[0].PublicId, new() { Level = "Error", Search = "encontrar" });
        Assert.Equal(22, filtered.Total);
        Assert.All(filtered.Items, log => { Assert.Equal("Error", log.Level); Assert.StartsWith("encontrar-", log.Message); });
        Assert.Empty(db.ChangeTracker.Entries<ConnectorRunLog>());
        Assert.Equal(0, (await service.GetLogsAsync(Guid.NewGuid(), new())).Total);
        Assert.Equal(OperationStatus.NotFound, (await management.GetRunLogsAsync(Guid.NewGuid(), new())).Status);
        Assert.Null(await service.GetDiagnosticAsync(runs[0].PublicId));
        var diagnostic = await service.GetDiagnosticAsync(runs[1].PublicId);
        Assert.NotNull(diagnostic); Assert.Equal("diagnostico-tardio", diagnostic.Id);
        Assert.Equal("RFC_SINTETICA", diagnostic.Context.RfcName);
        Assert.Equal("Traza sintética", diagnostic.Trace);
        var serializedDiagnostic = JsonSerializer.SerializeToElement(diagnostic, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(serializedDiagnostic.TryGetProperty("internalId", out _));
        Assert.False(serializedDiagnostic.GetProperty("context").TryGetProperty("internalId", out _));
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await db.Database.ExecuteSqlRawAsync("SET XACT_ABORT ON;", ct);
            Assert.Equal(JsonSerializer.Serialize(diagnostic),
                JsonSerializer.Serialize(await service.GetDiagnosticAsync(runs[1].PublicId, ct)));
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT CONVERT(int,XACT_STATE()) AS Value").SingleAsync(ct));
        }, isolationLevel: System.Data.IsolationLevel.RepeatableRead);
        var publicAction = new ConnectorRunsController(service, null!, null!);
        var adminAction = new ConnectorManagementController(management);
        foreach (var action in new[] { await publicAction.Logs(runs[0].PublicId, new(), default),
            await adminAction.Logs(runs[0].PublicId, new(), default) })
        {
            var page = Assert.IsType<PagedResult<ConnectorRunLogPublicResponse>>(Assert.IsType<OkObjectResult>(action).Value);
            Assert.Equal(100, page.Items.Count); Assert.Equal(137, page.Total);
            Assert.All(page.Items, log => Assert.Equal(runs[0].PublicId, log.ConnectorRunId));
            var body = JsonSerializer.SerializeToElement(page, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(JsonValueKind.String, body.GetProperty("items")[0].GetProperty("connectorRunId").ValueKind);
            Assert.False(body.GetProperty("items")[0].TryGetProperty("id", out _));
        }
        await fixture.StartAsync<ConnectorRunsController>(sp => new ConnectorRunsController(
            new ConnectorService(sp.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>(), null!), null!, null!));
        using var anonymous = await fixture.Client.GetAsync($"/api/connectorruns/{runs[1].PublicId}/diagnostic");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        using var valid = await fixture.Client.GetAsync($"/api/connectorruns/{runs[0].PublicId}/logs?page=2&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var invalid = await fixture.Client.GetAsync($"/api/connectorruns/{runs[0].PublicId}/logs?pageSize=1000");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var diagnosticResponse = await fixture.Client.GetAsync($"/api/connectorruns/{runs[1].PublicId}/diagnostic");
        Assert.Equal(HttpStatusCode.OK, diagnosticResponse.StatusCode);
        using var diagnosticBody = JsonDocument.Parse(await diagnosticResponse.Content.ReadAsStringAsync());
        Assert.Equal("diagnostico-tardio", diagnosticBody.RootElement.GetProperty("diagnostic").GetProperty("id").GetString());
        using var emptyDiagnostic = await fixture.Client.GetAsync($"/api/connectorruns/{runs[0].PublicId}/diagnostic");
        Assert.Equal(HttpStatusCode.OK, emptyDiagnostic.StatusCode);
        using var emptyBody = JsonDocument.Parse(await emptyDiagnostic.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, emptyBody.RootElement.GetProperty("diagnostic").ValueKind);
        fixture.SetRole("SinAcceso");
        using var forbidden = await fixture.Client.GetAsync($"/api/connectorruns/{runs[1].PublicId}/diagnostic");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public void LogQueryRejectsInvalidLimitsAndSortDirection()
    {
        foreach (var request in new[] { new ConnectorRunLogQuery { Page = 0 }, new() { PageSize = 201 },
            new() { Level = new string('x', 33) }, new() { Search = new string('x', 401) }, new() { SortDir = "otro" } })
            Assert.False(Validator.TryValidateObject(request, new(request), [], true));
        var valid = new ConnectorRunLogQuery();
        Assert.True(Validator.TryValidateObject(valid, new(valid), [], true));
    }
}
