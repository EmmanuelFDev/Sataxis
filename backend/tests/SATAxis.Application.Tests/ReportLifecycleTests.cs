using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportLifecycleTests
{
    [Fact]
    public void ReportDefinitionCreationAcceptsAnOperationReasonButRejectsInternalState()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<CreateReportDefinitionRequest>(
            "{\"code\":\"REP\",\"name\":\"Reporte\",\"operationReason\":\"Alta solicitada\"}", options)!;
        Assert.Equal("Alta solicitada", request.ToPutRequest().OperationReason);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateReportDefinitionRequest>(
            "{\"code\":\"REP\",\"name\":\"Reporte\",\"creationPending\":true}", options));
    }

    [Fact]
    public void ReportRunKeepsAnOptionalNoActionForeignKeyAndAnUnfilteredIndex()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(ReportRun))!;
        var foreignKey = Assert.Single(entity.GetForeignKeys(), x =>
            x.PrincipalEntityType.ClrType == typeof(ReportDefinition)
            && x.Properties.Single().Name == nameof(ReportRun.ReportDefinitionId));

        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Contains(entity.GetIndexes(), x =>
            x.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(ReportRun.ReportDefinitionId) })
            && string.IsNullOrWhiteSpace(x.GetFilter()));
    }

    [Fact]
    public async Task GovernedDeleteKeepsDefinitionEffectiveUntilWorkerAndPreservesRunHistory()
    {
        await using var db = CreateDbContext();
        var definition = CreateDefinition("REPORT_HISTORY");
        db.ReportDefinitions.Add(definition);
        await db.SaveChangesAsync();
        var run = new ReportRun
        {
            ReportDefinitionId = definition.Id,
            RunNumber = "RPT-0001",
            ReportCode = definition.Code,
            Format = "HTML",
            Status = "Completed",
            CompletedAt = DateTimeOffset.UtcNow,
            ContentType = "text/html",
            Content = "<p>evidencia histórica</p>",
            FiltersJson = "{\"scope\":\"all\"}",
            Error = string.Empty
        };
        db.ReportRuns.Add(run);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new ReportService(db, tasks: tasks);

        var requested = await service.DeleteDefinitionAsync(definition.PublicId);

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var effective = await db.ReportDefinitions.IgnoreQueryFilters().SingleAsync(x => x.Id == definition.Id);
        Assert.False(effective.IsDeleted);
        Assert.True(effective.IsActive);
        await service.DecorateDefinitionDeletionStateAsync(new[] { effective });
        Assert.True(effective.DeletionPending);
        Assert.NotNull(effective.DeletionTaskId);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateDefinitionMutationAsync(definition.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.ReportDefinitionEntityType);
        var pendingResponse = await service.ToDefinitionResponseAsync(effective);
        var pendingOperation = Assert.Single(pendingResponse.GovernedOperations);
        Assert.Equal(task.PublicId, pendingOperation.TaskId);
        Assert.True(pendingOperation.IsPending);
        Assert.True(pendingResponse.DeletionPending);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteDefinitionByInternalIdAsync(definition.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        task.Status = ExecutionQueueStatuses.Completed;
        task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var deleted = await db.ReportDefinitions.IgnoreQueryFilters().SingleAsync(x => x.Id == definition.Id);
        var preservedRun = await db.ReportRuns.IgnoreQueryFilters().SingleAsync(x => x.Id == run.Id);
        Assert.True(deleted.IsDeleted);
        Assert.True(deleted.IsActive);
        Assert.False(preservedRun.IsDeleted);
        Assert.Equal("<p>evidencia histórica</p>", preservedRun.Content);
        Assert.Equal("{\"scope\":\"all\"}", preservedRun.FiltersJson);
        Assert.NotNull(await service.GetRunAsync(run.PublicId));
        var definitions = await service.GetDefinitionsAsync([definition.Code]);
        var tombstone = Assert.Single(definitions, item => item.Id == definition.PublicId);
        Assert.True(tombstone.IsDeleted);
        Assert.False(tombstone.DeletionPending);
        Assert.Empty(tombstone.GovernedOperations);
    }

    [Fact]
    public async Task DeleteIsBlockedByActiveRunsAndEveryLiveScheduledProcess()
    {
        await using var db = CreateDbContext();
        var runningDefinition = CreateDefinition("RUNNING_REPORT");
        var scheduledDefinition = CreateDefinition("SCHEDULED_REPORT");
        db.ReportDefinitions.AddRange(runningDefinition, scheduledDefinition);
        await db.SaveChangesAsync();
        db.ReportRuns.Add(new ReportRun
        {
            ReportDefinitionId = runningDefinition.Id,
            RunNumber = "RPT-0002",
            ReportCode = runningDefinition.Code,
            Status = "Running"
        });
        db.ScheduledJobs.Add(new ScheduledJob
        {
            Code = scheduledDefinition.Code,
            Name = "Reporte programado inactivo",
            JobType = "Report",
            IsEnabled = false,
            Status = "Idle"
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new ReportService(db, tasks: tasks);

        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteDefinitionAsync(runningDefinition.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteDefinitionAsync(scheduledDefinition.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityType == ModelActionExecutionPolicies.ReportDefinitionEntityType)
            .ToListAsync());
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ReportDefinitionDeleteIsConfigurableAndReportRunsExposeNoAdministrativeMutation()
    {
        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.ReportDefinitionEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);

        var root = FindRepositoryRoot();
        var controller = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        var contracts = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Abstractions", "IReportService.cs"));
        var service = BackendSourceGroupReader.ReadInfrastructureServiceSources(root);
        var worker = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs"));
        var repository = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "api", "reportsHistoryRepository.ts"));
        var hook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "hooks", "useReportsHistory.ts"));
        var page = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "pages", "ReportsHistoryPage.tsx"));
        var columns = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "components", "reportsHistoryColumns.tsx"));
        var detail = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "components", "ReportsHistoryDetail.tsx"));
        var preview = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "reports-history", "components", "ArchivedReportPreview.tsx"));

        Assert.Contains("DeleteDefinitionAsync", controller + contracts + service, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteDefinitionByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("DeleteRunAsync", controller + contracts + service, StringComparison.Ordinal);
        Assert.DoesNotContain("runs/{id}/schedule", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("removeReportRun", repository + hook, StringComparison.Ordinal);
        Assert.DoesNotContain("deleteRun", hook + page + columns + detail + preview, StringComparison.Ordinal);
        Assert.DoesNotContain(">Eliminar<", page + columns + detail + preview, StringComparison.Ordinal);
    }

    private static ReportDefinition CreateDefinition(string code)
    {
        return new()
        {
            Code = code,
            RowVersion = new byte[8],
            Name = code,
            Description = "Definición de prueba",
            Category = "Pruebas",
            DefaultFormat = "HTML",
            QueryType = "BuiltIn",
            IsActive = true
        };
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"report-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-ciclo-reportes";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "report-lifecycle-test";
        public string RequestPath => "/tests/report-lifecycle";
        public string HttpMethod => "DELETE";
    }
}
