using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Theory]
    [InlineData("payload")]
    [InlineData("result")]
    [InlineData("internal")]
    [InlineData("queue")]
    public async Task ReportTaskResourceUsesItsExactExportAndMetadataWithoutLoadingTheArtifact(string reference)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var user = (await UsersAsync(seed))[0];
        var queueId = Guid.NewGuid();
        var report = new ReportRun { RunNumber = "RPT-TASK-ORIGINAL", ReportCode = "AUD_LOGIN",
            FiltersJson = "{\"customReportName\":\"Ingresos a la aplicación\"}",
            ExportQueueItemPublicId = queueId, Content = "archivo reservado", PdfSnapshotJson = "{\"reservado\":true}" };
        seed.Add(report); await seed.SaveChangesAsync();
        var item = new ExecutionQueueItem { PublicId = queueId, JobType = ExecutionQueueTypes.ReportGeneration,
            EntityType = nameof(ReportRun), EntityId = reference == "internal" ? report.Id : null,
            PayloadJson = reference == "payload" ? JsonSerializer.Serialize(new { reportId = report.PublicId }) : "{}",
            ResultJson = reference == "result" ? JsonSerializer.Serialize(new { id = report.PublicId }) : "{}" };
        seed.Add(item); await seed.SaveChangesAsync();
        seed.Add(new ReportRun { RunNumber = "RPT-TASK-NEWER", ReportCode = report.ReportCode,
            FiltersJson = "{\"customReportName\":\"Otra exportación\"}" });
        await seed.SaveChangesAsync();

        var guard = new ReportPayloadReadGuard();
        await using var read = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(guard).Options);
        var worker = (await new SATAxis.Infrastructure.Services.ExecutionQueueService(read, new ModelReviewUser(user))
            .GetAsync(item.PublicId))!;
        var context = Assert.IsType<SATAxis.Application.Notifications.NotificationContextDto>(worker.ChangeContext);
        Assert.Equal("Ejecución del reporte", context.ResourceType);
        Assert.Equal("Ingresos a la aplicación", context.Resource);
        Assert.Equal("reportRun", context.PrimaryResource!.Kind);
        Assert.Equal(report.PublicId, context.PrimaryResource.Id);

        var restricted = await new NotificationEventSummaryQuery(read, [])
            .EnrichTaskResourceAsync(context, item, default);
        Assert.Null(restricted.PrimaryResource);
        Assert.Equal(context.ResourceType, restricted.ResourceType);
        Assert.Equal(context.Resource, restricted.Resource);
        report.IsDeleted = true; await seed.SaveChangesAsync();
        worker = (await new SATAxis.Infrastructure.Services.ExecutionQueueService(read, new ModelReviewUser(user))
            .GetAsync(item.PublicId))!;
        Assert.Null(worker.ChangeContext!.PrimaryResource);
        Assert.Equal(context.Resource, worker.ChangeContext.Resource);
        item.PayloadJson = JsonSerializer.Serialize(new { reportId = Guid.NewGuid() });
        var unavailable = await new NotificationEventSummaryQuery(read, [])
            .EnrichTaskResourceAsync(context, item, default);
        Assert.Equal("Ejecución del reporte", unavailable.ResourceType);
        Assert.Equal("Exportación no disponible", unavailable.Resource);
        Assert.Null(unavailable.PrimaryResource);
        Assert.NotEmpty(guard.Commands);
    }

    [Fact]
    public async Task AccessTaskResourcesKeepSeparateAuthorizedPublicLinksAndUnavailableLabels()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "PARTS", FirstName = "Ana", LastName = "Vega" };
        var application = new BusinessApplication { Code = "PARTS-APP", Name = "Aplicación de prueba" };
        db.AddRange(person, application); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "PARTS-TASK", PersonId = person.Id,
            BusinessApplicationId = application.Id, RemediationType = "GovernedAccountResolveOrLink",
            Status = AccessRemediationStatuses.Failed };
        db.Add(task); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Failed };
        db.Add(item); await db.SaveChangesAsync();
        var roles = await new NotificationAccessPolicy(db).RolesAsync(user.Id, default);
        var context = await NotificationContextQuery.ForAccessAsync(db, task, default, roles);
        Assert.Equal(2, context.ResourceParts.Count);
        var identityPart = Assert.Single(context.ResourceParts, x => x.ResourceType == "Identidad");
        Assert.Equal("Ana Vega", identityPart.Resource); Assert.Equal(person.PublicId, identityPart.Link!.Id);
        var applicationPart = Assert.Single(context.ResourceParts, x => x.ResourceType == "Aplicación");
        Assert.Equal(application.PublicId, applicationPart.Link!.Id); Assert.Equal("application", applicationPart.Link.Kind);
        var worker = (await new SATAxis.Infrastructure.Services.ExecutionQueueService(db, new ModelReviewUser(user))
            .GetAsync(item.PublicId))!;
        Assert.Equal(JsonSerializer.Serialize(context.ResourceParts), JsonSerializer.Serialize(worker.ChangeContext!.ResourceParts));
        var restricted = await NotificationContextQuery.ForAccessAsync(db, task, default,
            [new SysRole { Code = "SOLO_IDENTIDADES", SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"persons\",\"view\":true}]}" }]);
        Assert.NotNull(restricted.ResourceParts[0].Link); Assert.Null(restricted.ResourceParts[1].Link);
        Assert.Equal(context.Resource, restricted.Resource);
        application.CreationPending = true; await db.SaveChangesAsync();
        Assert.Null((await NotificationContextQuery.ForAccessAsync(db, task, default, roles)).ResourceParts[1].Link);
        application.CreationPending = false; application.IsDeleted = true;
        application.Name = "Aplicación con otro nombre";
        await db.SaveChangesAsync();
        var deleted = await NotificationContextQuery.ForAccessAsync(db, task, default, roles);
        Assert.Equal("Aplicación de prueba", deleted.ResourceParts[1].Resource);
        Assert.Null(deleted.ResourceParts[1].Link);
        var comparison = Assert.Single(deleted.Changes);
        Assert.Equal("Estado físico previo no confirmado al solicitar", comparison.Before);
        Assert.Contains("Aplicación de prueba", comparison.After);
        Assert.DoesNotContain(application.Name, comparison.After);
    }

    [Fact]
    public async Task TaskResourceKeepsTheRootIdentityAndItsHistoricalNameInsteadOfARelatedIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var person = new Person { EmployeeNumber = "ROOT", FirstName = "Ana", LastName = "Actual" };
        var other = new Person { EmployeeNumber = "RELATED", FirstName = "Otra", LastName = "Identidad" };
        db.AddRange(person, other); await db.SaveChangesAsync();
        var before = JsonSerializer.Serialize(new { name = "Ana Vega histórica", personId = other.Id });
        var after = JsonSerializer.Serialize(new { name = "Ana Actual", personId = other.Id });
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = person.Id, OperationType = ExecutionOperationTypes.UpdateAttributes,
            PayloadJson = JsonSerializer.Serialize(new { beforeJson = before, afterJson = after })
        };
        db.Add(item); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var task = (await new AccessChangeTaskApplicationService(db, new ModelReviewUser(user)).GetByIdAsync(item.PublicId))!;
        Assert.Equal("Identidad", task.ChangeContext!.ResourceType);
        Assert.Equal("Ana Vega histórica", task.ChangeContext.Resource);
        Assert.Equal(person.PublicId, task.ChangeContext.PrimaryResource!.Id);
        Assert.Equal("person", task.ChangeContext.PrimaryResource.Kind);
        Assert.Contains(task.Resources, x => x.Kind == "person" && x.Id == other.PublicId);
        Assert.Contains(task.Resources, x => x.Kind == "person" && x.Id == person.PublicId);
    }
}
