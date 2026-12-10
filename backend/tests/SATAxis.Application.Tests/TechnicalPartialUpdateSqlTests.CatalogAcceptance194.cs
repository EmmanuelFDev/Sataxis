using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("ReportDefinition", false), InlineData("ReportDefinition", true)]
    [InlineData("MatrixGroup", false), InlineData("MatrixGroup", true)]
    [InlineData("MatrixTemplate", false), InlineData("MatrixTemplate", true)]
    [InlineData("ScheduledJob", false), InlineData("ScheduledJob", true)]
    public async Task CatalogAcceptanceEvent194CoversTheRemainingUpdatesStatesAndDeletions(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, kind);
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == kind).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var tasks = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var audit = PartialUpdateSqlFixture.Audit(db);
        AccessChangeTaskApplicationService SubmissionTasks() => governed ? tasks
            : new(db, new LocalModelChangeTestActor(actors.Requester).ForSubmission(), audit: audit);
        ReportService Reports() => new(db, tasks: SubmissionTasks(), audit: audit);
        var groups = new MatrixGroupManagementService(db, tasks, PartialUpdateSqlFixture.Audit(db));
        var templates = new MatrixTemplateApplicationService(db, new MatrixPublicBoundaryService(db), tasks, PartialUpdateSqlFixture.Audit(db));
        ScheduledJobService Jobs() => new(db, new ExecutionQueueService(db), SubmissionTasks(), audit);
        async Task Finish()
        {
            if (!governed) return;
            var reports = Reports();
            var jobs = Jobs();
            var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == kind && x.FinishedAt == null);
            root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            if (root.OperationType == ExecutionOperationTypes.Delete)
            {
                var response = kind switch
                {
                    nameof(ReportDefinition) => await reports.ApplyDeleteDefinitionByInternalIdAsync(root.EntityId!.Value, root.Id),
                    nameof(MatrixGroup) => await groups.ApplyDeleteByInternalIdAsync(root.EntityId!.Value, root.Id),
                    nameof(MatrixTemplate) => await templates.ApplyDeleteTemplateByInternalIdAsync(root.EntityId!.Value, root.Id),
                    _ => await jobs.ApplyDeleteByInternalIdAsync(root.EntityId!.Value, root.Id)
                };
                Assert.True((int)response.Status < 400);
            }
            else if (kind == nameof(ReportDefinition)) await reports.ApplyDefinitionByInternalTaskIdAsync(root.Id);
            else if (kind == nameof(MatrixGroup)) await groups.ApplyDefinitionByInternalTaskIdAsync(root.Id);
            else if (kind == nameof(MatrixTemplate)) await templates.ApplyDefinitionByInternalTaskIdAsync(root.Id);
            else await jobs.ApplyConfigurationByInternalTaskIdAsync(root.Id);
            await FinishTechnicalNotice194Async(db, root);
        }
        async Task AssertFacts(int count)
        {
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == kind).ToArrayAsync();
            Assert.Equal(count, facts.Length); Assert.All(facts, fact => Assert.Equal("ProcessResult", fact.Kind));
            var ids = facts.Select(x => x.Id).ToArray();
            var copies = await db.UserNotifications.Where(x => ids.Contains(x.NotificationOccurrenceId)).ToArrayAsync();
            Assert.Equal(count, copies.Length); Assert.All(copies, copy => Assert.Equal(actors.Requester.Id, copy.RecipientSysUserId));
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        Guid id;
        if (kind == nameof(ReportDefinition))
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Reports().CreateDefinitionAsync(new() { Code = "CRUD194", Name = "Reporte inicial", QueryType = "LIST_PERSONS" })).Status);
            await Finish(); await AssertFacts(1); id = await db.ReportDefinitions.Select(x => x.PublicId).SingleAsync();
            async Task Save(string name, bool active)
            {
                var current = await db.ReportDefinitions.SingleAsync(x => x.PublicId == id); await db.Entry(current).ReloadAsync();
                var put = new PutReportDefinitionRequest { RowVersion = current.RowVersion.ToArray(), Code = current.Code, Name = name,
                    Description = current.Description, Category = current.Category, DefaultFormat = current.DefaultFormat, QueryType = current.QueryType, IsActive = active };
                Assert.True((int)(await Reports().SaveDefinitionAsync(id, put)).Status < 400);
            }
            await Save("Reporte actualizado", true); await Finish(); await AssertFacts(2);
            await Save("Reporte actualizado", true); await AssertFacts(2);
            await Save("Reporte actualizado", false); await Finish(); await AssertFacts(3);
            await Save("Reporte actualizado", true); await Finish(); await AssertFacts(4);
            Assert.True((int)(await Reports().DeleteDefinitionAsync(id, operationReason: "Baja de prueba")).Status < 400);
        }
        else if (kind == nameof(MatrixGroup))
        {
            Assert.Equal(OperationStatus.Success, (await groups.CreateAsync(new MatrixGroup { Name = "Grupo inicial" })).Status);
            await Finish(); await AssertFacts(1); id = await db.MatrixGroups.Select(x => x.PublicId).SingleAsync();
            async Task Save()
            {
                var current = await db.MatrixGroups.SingleAsync(x => x.PublicId == id); await db.Entry(current).ReloadAsync();
                Assert.Equal(OperationStatus.Success, (await groups.UpdateAsync(id, new PutMatrixGroupRequest {
                    RowVersion = current.RowVersion.ToArray(), Name = "Grupo actualizado", Description = current.Description })).Status);
            }
            await Save(); await Finish(); await AssertFacts(2); await Save(); await AssertFacts(2);
            Assert.True((int)(await groups.DeleteAsync(id, operationReason: "Baja de prueba")).Status < 400);
        }
        else if (kind == nameof(MatrixTemplate))
        {
            Assert.Equal(OperationStatus.Success, (await templates.SaveDefinitionAsync(null, new("CRUD194", "Plantilla inicial", "", "ByUser", null, null))).Status);
            await Finish(); await AssertFacts(1); id = await db.MatrixTemplates.Select(x => x.PublicId).SingleAsync();
            async Task Save()
            {
                var current = (await templates.GetDefinitionAsync(id))!;
                var put = new PutMatrixTemplateRequest { RowVersion = current.RowVersion, Code = current.Code, Name = "Plantilla actualizada",
                    Description = current.Description, MatrixType = current.MatrixType, TechnicalPlatformId = current.TechnicalPlatformId,
                    BusinessApplicationId = current.BusinessApplicationId, Fields = current.Fields };
                Assert.Equal(OperationStatus.Success, (await templates.SaveDefinitionAsync(id, put.ToSaveRequest(), put)).Status);
            }
            await Save(); await Finish(); await AssertFacts(2); await Save(); await AssertFacts(2);
            Assert.True((int)(await templates.DeleteTemplateAsync(id, operationReason: "Baja de prueba")).Status < 400);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Jobs().CreateConfigurationAsync(new() { Code = "CRUD194", Name = "Proceso inicial", JobType = "Report",
                ScheduleType = "Manual", ParametersJson = "{\"reportCode\":\"AUD_ACTIVITY\",\"format\":\"CSV\"}", NotificationRecipientUserIds = [actors.Owner.PublicId] })).Status);
            await Finish(); await AssertFacts(1); id = await db.ScheduledJobs.Select(x => x.PublicId).SingleAsync();
            async Task Save(string name, bool enabled)
            {
                var current = await db.ScheduledJobs.SingleAsync(x => x.PublicId == id); await db.Entry(current).ReloadAsync();
                var put = new PutScheduledJobRequest { RowVersion = current.RowVersion.ToArray(), Code = current.Code, Name = name, JobType = current.JobType,
                    ScheduleType = current.ScheduleType, CronExpression = current.CronExpression, ParametersJson = current.ParametersJson,
                    IsEnabled = enabled, NotificationRecipientUserIds = [actors.Owner.PublicId] };
                Assert.True((int)(await Jobs().UpdateConfigurationAsync(id, put)).Status < 400);
            }
            await Save("Proceso actualizado", true); await Finish(); await AssertFacts(2);
            await Save("Proceso actualizado", true); await AssertFacts(2);
            await Save("Proceso actualizado", false); await Finish(); await AssertFacts(3);
            await Save("Proceso actualizado", true); await Finish(); await AssertFacts(4);
            Assert.True((int)(await Jobs().DeleteAsync(id, operationReason: "Baja de prueba")).Status < 400);
        }
        await Finish(); await AssertFacts(kind is nameof(ReportDefinition) or nameof(ScheduledJob) ? 5 : 3);
        await using var verify = fixture.CreateContext();
        Assert.True(kind switch {
            nameof(ReportDefinition) => await verify.ReportDefinitions.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted),
            nameof(MatrixGroup) => await verify.MatrixGroups.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted),
            nameof(MatrixTemplate) => await verify.MatrixTemplates.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted),
            _ => await verify.ScheduledJobs.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted) });
    }
}
