using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ChangeTaskReportPageSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReportPageUsesTheOperationalSqlPageAndFilteredExportKeepsEveryMatchingTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        db.AddRange(Enumerable.Range(1, 140).Select(index => new ExecutionQueueItem {
            JobType = ExecutionQueueTypes.RoleModelApplication, EntityType = nameof(TechnicalRole), EntityId = index,
            OperationType = ExecutionOperationTypes.UpdateAttributes, Status = index <= 137 ? ExecutionQueueStatuses.Completed : ExecutionQueueStatuses.Paused,
            ProgressMessage = $"Operación {index:D3}", PayloadJson = "{}", ResultJson = "{}" }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var native = await tasks.ListAsync(2, 100, null, "Completed", null, sortBy: "createdAt", sortDir: "desc");
        var nativeTrips = Assert.IsType<long>(connection.RetrieveStatistics()["ServerRoundtrips"]);
        connection.ResetStatistics();
        var reportWindow = await tasks.ListAsync(1, 100, null, "Completed", null, sortBy: "createdAt", sortDir: "desc",
            reportEntityIds: native.Items.Select(item => item.InternalId).ToArray());
        Assert.Equal(native.Items.Select(ReportSignature), reportWindow.Items.Select(ReportSignature));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["ServerRoundtrips"]) < nativeTrips,
            "La ventana del reporte no necesita calcular decisiones ni acciones por cada tarea.");
        var root = Path.Combine(Path.GetTempPath(), "sataxis-change-task-report", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store, tasks: tasks);
            var filters = new Dictionary<string, string> { ["selectedColumns"] = "id_publico,operacion,estado,creado",
                ["status"] = "Completed", ["sortBy"] = "createdAt", ["sortDir"] = "desc" };
            var page = await service.QueryAsync(new("LIST_ACCESS_CHANGE_TASKS", FiltersJson: JsonSerializer.Serialize(filters), Page: 2, PageSize: 100));
            Assert.Equal(137, page.Total); Assert.Equal(37, page.Items.Count); Assert.Equal("137", page.Kpis["Filas"]);
            Assert.Equal(native.Items.Select(item => item.Id.ToString()), page.Items.Select(item => item["id_publico"]));
            filters["column_operacion"] = "Operación 001";
            var one = await service.QueryAsync(new("LIST_ACCESS_CHANGE_TASKS", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 100));
            Assert.Equal(1, one.Total); Assert.Equal("Operación 001", Assert.Single(one.Items)["operacion"]);
            var actor = new SysUser { Username = "solicitante-reporte", DisplayName = "Solicitante del reporte", IsActive = true };
            db.Add(actor);
            await db.SaveChangesAsync();
            var local = new ModelChangeRequest
            {
                EntityType = nameof(SysGroup), EntityId = 1, OperationType = "UpdateAttributes",
                RequestedBySysUserId = actor.Id, RequestSource = "UI", SubmissionKey = Guid.NewGuid(),
                IntentHash = new string('a', 64), Status = "Applied", ApprovalStatus = "NotRequired", AppliedAt = DateTimeOffset.UtcNow,
                PayloadJson = JsonSerializer.Serialize(new { action = "Operación local", operationTypes = new[] { "UpdateAttributes" },
                    reason = "Actualizar grupo", requiredApprovalCount = 0, jobType = ExecutionQueueTypes.OperationalCatalogLifecycle }),
                Snapshot = new ModelChangeSnapshot { BeforeJson = "{\"name\":\"Grupo\"}", AfterJson = "{\"name\":\"Ventas\"}",
                    EffectiveJson = "{\"name\":\"Ventas\"}" }
            };
            db.Add(local);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            filters["column_operacion"] = "Operación local";
            var mixed = await service.QueryAsync(new("LIST_ACCESS_CHANGE_TASKS", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 100));
            Assert.Equal(1, mixed.Total);
            var localRow = Assert.Single(mixed.Items);
            Assert.Equal(local.PublicId.ToString(), localRow["id_publico"]);
            Assert.Equal("Aplicada", localRow["estado"]);
            filters.Remove("column_operacion");
            var generated = await service.GenerateAsync(new("LIST_ACCESS_CHANGE_TASKS", "CSV", FiltersJson: JsonSerializer.Serialize(filters)));
            var run = await db.ReportRuns.AsNoTracking().SingleAsync(item => item.PublicId == generated.Id);
            Assert.True(generated.Status == "Completed", run.Error);
            await using var stream = await store.OpenReadAsync(run.Content);
            using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(stream!, System.Text.Encoding.UTF8)
                { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
            parser.SetDelimiters(";"); Assert.NotNull(parser.ReadFields());
            var ids = new HashSet<string>();
            while (!parser.EndOfData) Assert.True(ids.Add(parser.ReadFields()![0]), "El reporte duplicó una ficha.");
            Assert.Equal(138, ids.Count);
            Assert.Contains(local.PublicId.ToString(), ids);
            Assert.All(native.Items, item => Assert.Contains(item.Id.ToString(), ids));
            Assert.DoesNotContain(db.ChangeTracker.Entries(), entry => entry.Entity is ExecutionQueueItem
                or AccessChangeEntitySnapshot or ModelChangeRequest or ModelChangeSnapshot);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static string ReportSignature(AccessChangeTaskDto item) => JsonSerializer.Serialize(new {
        item.Id, item.InternalId, item.JobType, item.OperationType, item.EntityType, item.Status, item.Summary,
        item.ProgressPercent, item.CreatedAt, item.AvailableAt, item.StartedAt, item.FinishedAt,
        item.OperationLabel, StatusLabel = AccessChangeTaskDisplayOrdering.StatusLabel(item),
        EntityLabel = AccessChangeTaskDisplayOrdering.EntitySortLabel(item) });
}
